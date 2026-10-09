using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ ShiftNormal);

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    IReadOnlyList<long> Ids,
    DimensionType Type,
    TextLayoutChainAxes Layout,
    Line DimensionLine,
    DimLine Source);

// Create только TryCreateDimension. Транзакция, политика и раскладка — у координатора.
internal static class DimensionPlacement
{
    private sealed record PlacementCandidate(XYZ Direction, int RequestIndex)
    {
        public List<PlanLineDimensioner.PickedFace> Faces { get; init; } = [];

        // Кому отдана грань Faces[k]: Chain — RequestIndex владельца, Witness — номер его грани. null — своя.
        public LedgerOwner?[] Owners { get; init; } = [];

        public bool Gives { get; init; }

        public double DensityStepMm { get; init; }

        // Id линии без грани в размере и причина. Пусто у счётчика references.
        public Dictionary<long, string> Miss { get; init; } = [];
    }

    // Candidates[i].RequestIndex == i: периметр, затем помещения.
    private sealed record Batch(IReadOnlyList<PlacementCandidate> Candidates, IReadOnlyList<DimensionPlacementRequest> Requests);

    // Созданные размеры и их линии — для шага 16 Анализ.
    internal static List<(DimLine Source, Dimension Dimension)> CreateDimensionsInOrder(
        View view,
        DimensionTextLayoutSession layout,
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        PlanLineDimensioner.GeometryCache cache)
    {
        Batch batch = Build(perimeterLines, roomLines);
        List<PlacementCandidate> candidates = WithOwners(layout, batch, WithReferences(view, cache, batch));
        var perimeter = new List<PlacementCandidate>();
        var horizontal = new List<PlacementCandidate>();
        var vertical = new List<PlacementCandidate>();
        foreach (PlacementCandidate candidate in candidates)
        {
            (batch.Requests[candidate.RequestIndex].Source.IsPerimeter ? perimeter
                : IsHorizontal(candidate.Direction) ? horizontal
                : vertical).Add(candidate);
        }

        perimeter.Sort(Denser);
        horizontal.Sort(Denser);
        vertical.Sort(Denser);

        bool[] owns = new bool[candidates.Count];
        foreach (LedgerOwner? owner in candidates.SelectMany(static candidate => candidate.Owners))
        {
            if (owner is LedgerOwner found)
            {
                owns[found.Chain] = true;
            }
        }

        // landed[i][k] — грань k владельца i стоит в его созданном размере.
        var landed = new bool[]?[candidates.Count];
        var created = new List<(DimLine Source, Dimension Dimension)>();
        foreach (PlacementCandidate placement in perimeter.Concat(horizontal).Concat(vertical))
        {
            DimensionPlacementRequest request = batch.Requests[placement.RequestIndex];
            bool[] keep = Kept(batch, placement, landed);
            List<Reference> references = [.. placement.Faces.Where((_, k) => keep[k]).Select(static face => face.Reference)];
            string miss = MissText(placement, keep);
            if (PlanLineDimensioner.TryCreateDimension(view, request.DimensionLine, references, request.Type, request.Source.TraceId) is Dimension dimension)
            {
                if (owns[placement.RequestIndex])
                {
                    landed[placement.RequestIndex] = dimension.References.Size == references.Count
                        ? keep
                        : Landed(view.Document, placement.Faces, keep, dimension);
                }

                layout.Remember(dimension, request.Layout);
                created.Add((request.Source, dimension));
                DimLineJournal.NoteDimension(request.Source, ElementIdHelper.GetRaw(dimension.Id), miss);
            }
            else if (request.Source.TraceId != 0)
            {
                DimLineJournal.Note(DimLineJournal.Dimensions, "#" + request.Source.TraceId + " nodim" + miss);
            }
        }

        return created;
    }

    private static Batch Build(IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        var placements = new List<PlacementCandidate>(perimeterLines.Count + roomLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        foreach (DimLine line in perimeterLines.Concat(roomLines))
        {
            if (line.TryToLine(PlanDimensionSettings.CutZ) is Line geometry)
            {
                Append(placements, requests, line, geometry);
            }
        }

        return new Batch(placements, requests);
    }

    // Порядок — по плотности references, не по числу Id.
    private static void Append(
        List<PlacementCandidate> placements,
        List<DimensionPlacementRequest> requests,
        DimLine line,
        Line geometry)
    {
        IReadOnlyList<long> bound = RoomLineDimensionIdCollector.CollectBoundElementIds(line);
        XYZ direction = geometry.Direction;
        placements.Add(new PlacementCandidate(
            new XYZ(direction.X, direction.Y, 0),
            requests.Count));
        requests.Add(new DimensionPlacementRequest(
            geometry,
            bound,
            ForDirection(direction),
            new TextLayoutChainAxes(direction, line.ShiftNormal),
            WithOverhang(geometry),
            line));
    }

    internal static DimensionType ForDirection(XYZ direction)
        => IsHorizontal(direction)
            ? PlanDimensionSettings.HorizontalType
            : PlanDimensionSettings.VerticalType;

    private static bool IsHorizontal(XYZ direction)
    {
        double absX = Math.Abs(direction.X);
        double absY = Math.Abs(direction.Y);
        return absX >= absY;
    }

    // Один раз: и порядок размещения, и сам размер.
    private static List<PlacementCandidate> WithReferences(View view, PlanLineDimensioner.GeometryCache cache, Batch batch)
        => [.. batch.Candidates.Select(candidate =>
        {
            DimensionPlacementRequest request = batch.Requests[candidate.RequestIndex];
            var miss = new Dictionary<long, string>();
            List<PlanLineDimensioner.PickedFace> faces = PlanLineDimensioner.CollectReferences(view, request.Line, request.Ids, cache, miss);
            // Снятые Id — только у PerpendicularOnly: после склейки с обычной линией (10–12) пометки нет, чужие снятые Id не берём.
            if (faces.Count < 2 && request.Source.PerpendicularOnly && request.Source.StrippedIds.Count > 0)
            {
                // Только перпендикулярные стены не дали двух граней (проём на конце): размер лучше торцов параллельной стены, чем никакого.
                long[] withParallel = [.. request.Ids.Union(request.Source.StrippedIds)];
                faces = PlanLineDimensioner.CollectReferences(view, request.Line, withParallel, cache, miss);
                DimLineJournal.Note(DimLineJournal.Dimensions, "#" + request.Source.TraceId + " parallel-fallback " + faces.Count);
            }

            return candidate with
            {
                Faces = faces,
                Miss = miss,
            };
        })];

    // Общая грань — у одной цепочки (ReferenceLedger). Факты — как у шага 16 Анализ, подписи — шириной рамки раскладки.
    // Плотность — шаг плотности DimensionReferenceDensity своих граней (не отданных), как у DimLineScore.
    private static List<PlacementCandidate> WithOwners(DimensionTextLayoutSession layout, Batch batch, List<PlacementCandidate> candidates)
    {
        ChainFact[] facts = [.. candidates.Select(candidate => Fact(layout, batch.Requests[candidate.RequestIndex], candidate))];
        LedgerOwner?[][] owners = ReferenceLedger.Assign(facts);
        return [.. candidates.Select((candidate, i) => candidate with
        {
            Owners = owners[i],
            Gives = owners[i].Any(static owner => owner is not null),
            DensityStepMm = DimensionReferenceDensity.Measure(
                [.. facts[i].Witnesses.Where((_, k) => owners[i][k] is null).Select(static witness => witness.AlongMm)]).StepMm,
        })];
    }

    // DimensionId — RequestIndex: при равенстве уступает поздняя. Зазор спереди — WallAxisGapMm линии.
    private static ChainFact Fact(DimensionTextLayoutSession layout, DimensionPlacementRequest request, PlacementCandidate candidate)
    {
        XYZ direction = request.Line.Direction;
        XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(direction.X, direction.Y, 0));
        XYZ normal = XYZ.BasisZ.CrossProduct(along);
        List<WitnessFact> witnesses = [.. candidate.Faces.Select(face => DimensionAnalysisCollector.Fact(face.Corners, along, normal, face.HostId, face.Host))];
        LabelMetrics glyph = layout.Glyphs(request.Type);
        List<LabelFact> labels = ReferenceLedger.Labels(
            witnesses,
            chars => UnitManager.FootToMm(glyph.ForText(new VisibleText(chars, Overridden: false)).Width),
            UnitManager.FootToMm(glyph.Height));
        return new ChainFact(
            candidate.RequestIndex,
            request.Source.IsPerimeter,
            along.X,
            along.Y,
            UnitManager.FootToMm(request.Line.Origin.DotProduct(normal)),
            witnesses,
            labels,
            request.Source.WallAxisGapMm,
            BackGapMm: 0,
            BeyondGapMm: 0,
            Room: string.Empty,
            RoomAreaM2: 0);
    }

    // Грань отдаётся, только если уже стоит в созданном размере владельца: иначе остаётся — дубль лучше потери.
    private static bool[] Kept(Batch batch, PlacementCandidate placement, bool[]?[] landed)
    {
        bool[] keep = new bool[placement.Faces.Count];
        var owners = new SortedSet<int>();
        for (int k = 0; k < keep.Length; k++)
        {
            keep[k] = placement.Owners[k] is not LedgerOwner owner || landed[owner.Chain]?[owner.Witness] != true;
            if (!keep[k])
            {
                owners.Add(batch.Requests[placement.Owners[k]!.Value.Chain].Source.TraceId);
            }
        }

        DimLine source = batch.Requests[placement.RequestIndex].Source;
        if (owners.Count > 0 && source.TraceId != 0)
        {
            DimLineJournal.Note(DimLineJournal.Dimensions, "#" + source.TraceId + " ledger gave " + keep.Count(static kept => !kept) + " to " + string.Join(" ", owners.Select(static id => "#" + id)));
        }

        return keep;
    }

    // Грань не дошла до NewDimension. ledger — отдана другой цепочке и там встала.
    private static string MissText(PlacementCandidate placement, bool[] keep)
    {
        var parts = new SortedDictionary<long, string>(placement.Miss);
        var keptHosts = new HashSet<long>();
        for (int index = 0; index < placement.Faces.Count; index++)
        {
            long hostId = placement.Faces[index].HostId;
            if (hostId == 0)
            {
                continue;
            }

            if (keep[index])
            {
                _ = keptHosts.Add(hostId);
                _ = parts.Remove(hostId);
            }
            else if (placement.Owners[index] is not null && !keptHosts.Contains(hostId) && !parts.ContainsKey(hostId))
            {
                parts[hostId] = "ledger";
            }
        }

        return parts.Count == 0
            ? string.Empty
            : " miss " + string.Join(" ", parts.Select(static pair => pair.Key + "=" + pair.Value));
    }

    // Leave-one-out снял одну грань: какие именно дошли — по стабильной ссылке.
    private static bool[] Landed(Document doc, List<PlanLineDimensioner.PickedFace> faces, bool[] keep, Dimension dimension)
    {
        HashSet<string> references = [.. dimension.References.Cast<Reference>().Select(reference => reference.ConvertToStableRepresentation(doc))];
        return [.. faces.Select((face, k) => keep[k] && references.Contains(face.Reference.ConvertToStableRepresentation(doc)))];
    }

    // Отдающие — после владельцев, иначе отдать нечего. Дальше плотнее (меньше шаг плотности) — раньше; при равенстве — порядок в Batch.
    private static int Denser(PlacementCandidate first, PlacementCandidate second)
    {
        int gives = first.Gives.CompareTo(second.Gives);
        if (gives != 0)
        {
            return gives;
        }

        int compared = first.DensityStepMm.CompareTo(second.DensityStepMm);
        return compared != 0 ? compared : first.RequestIndex.CompareTo(second.RequestIndex);
    }

    private static Line WithOverhang(Line line)
    {
        if (!line.IsBound)
        {
            return line;
        }

        double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        (XYZ start, XYZ end) = DimensionLineOverhang.Extend(startPoint, endPoint, overhangFt);
        XYZ overhangStart = new(start.X, start.Y, startPoint.Z);
        XYZ overhangEnd = new(end.X, end.Y, endPoint.Z);
        return Line.CreateBound(overhangStart, overhangEnd);
    }
}
