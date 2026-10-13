using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ ShiftNormal);

internal sealed record PreparedDimensionReferences(
    List<PlanLineDimensioner.PickedFace> Faces,
    Dictionary<long, string> Miss,
    bool UsesParallelFallback);

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    DimensionType Type,
    TextLayoutChainAxes Layout,
    Line DimensionLine,
    DimLine Source);

// Create только TryCreateDimension. Транзакция, политика и раскладка — у координатора.
internal static class DimensionPlacement
{
    private sealed record PlacementCandidate(int RequestIndex)
    {
        public List<PlanLineDimensioner.PickedFace> Faces { get; init; } = [];

        // Кому отдана грань Faces[k]: Chain — RequestIndex владельца, Witness — номер его грани. null — своя.
        public LedgerOwner?[] Owners { get; init; } = [];

        // Id линии без грани в размере и причина. Пусто у счётчика references.
        public Dictionary<long, string> Miss { get; init; } = [];
    }

    // Candidates[i].RequestIndex == i: периметр, затем помещения.
    private sealed record Batch(IReadOnlyList<PlacementCandidate> Candidates, IReadOnlyList<DimensionPlacementRequest> Requests);

    // Созданные размеры и их линии — для шага 15 Анализ.
    internal static List<(DimLine Source, Dimension Dimension)> CreateDimensionsInOrder(
        View view,
        DimensionTextLayoutSession layout,
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        IReadOnlyDictionary<int, PreparedDimensionReferences> prepared,
        PlanViewRun run)
    {
        DimLineJournal.Note(DimLineJournal.Dimensions, "miss: gone=нет элемента, level=не на GenLevel, skip=не стена и не ось, curtain=витраж, skew=ось не ||/⊥, grid=ось мимо, z=грань мимо CutZ, clip=проекция мимо отрезка, coplanar=та же плоскость, noface=нет граней, near=задавлена соседней гранью (порог NearbyParallelFaceMm), ends=оба торца, ledger=отдана другой цепочке");
        Batch batch = Build(perimeterLines, roomLines, run);
        List<PlacementCandidate> candidates = WithReferences(prepared, batch);
        ChainFact[] facts = [.. candidates.Select(candidate => Fact(view.Document, layout, batch.Requests[candidate.RequestIndex], candidate))];
        var ledger = new ReferenceLedger.Placement(facts);
        var created = new List<(DimLine Source, Dimension Dimension)>();
        foreach (int index in ledger.Order)
        {
            PlacementCandidate placement = candidates[index] with { Owners = ledger.Owners[index] };
            DimensionPlacementRequest request = batch.Requests[placement.RequestIndex];
            bool[] keep = ledger.Keep(index);
            NoteGiven(batch, placement, keep);
            List<Reference> references = [.. placement.Faces.Where((_, k) => keep[k]).Select(static face => face.Reference)];
            string miss = MissText(placement, keep);
            if (PlanLineDimensioner.TryCreateDimension(view, request.DimensionLine, references, request.Type, request.Source.TraceId) is Dimension dimension)
            {
                if (ledger.IsOwner(index))
                {
                    ledger.Confirm(index, dimension.References.Size == references.Count
                        ? keep
                        : Landed(view.Document, placement.Faces, keep, dimension));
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

    private static Batch Build(IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines, PlanViewRun run)
    {
        var placements = new List<PlacementCandidate>(perimeterLines.Count + roomLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        foreach (DimLine line in perimeterLines.Concat(roomLines))
        {
            if (run.ToLine(line) is Line geometry)
            {
                Append(placements, requests, line, geometry, run);
            }
        }

        return new Batch(placements, requests);
    }

    // Порядок — по плотности references, не по числу Id.
    private static void Append(
        List<PlacementCandidate> placements,
        List<DimensionPlacementRequest> requests,
        DimLine line,
        Line geometry,
        PlanViewRun run)
    {
        XYZ direction = geometry.Direction;
        placements.Add(new PlacementCandidate(requests.Count));
        requests.Add(new DimensionPlacementRequest(
            geometry,
            run.TypeFor(direction),
            new TextLayoutChainAxes(direction, line.ShiftNormal),
            WithOverhang(geometry),
            line));
    }

    // Один раз: и порядок размещения, и сам размер.
    private static List<PlacementCandidate> WithReferences(IReadOnlyDictionary<int, PreparedDimensionReferences> prepared, Batch batch)
        => [.. batch.Candidates.Select(candidate =>
        {
            DimensionPlacementRequest request = batch.Requests[candidate.RequestIndex];
            PreparedDimensionReferences selected = prepared[request.Source.TraceId];
            if (selected.UsesParallelFallback)
            {
                DimLineJournal.Note(DimLineJournal.Dimensions, "#" + request.Source.TraceId + " parallel-fallback " + selected.Faces.Count);
            }

            return candidate with
            {
                Faces = selected.Faces,
                Miss = selected.Miss,
            };
        })];

    // DimensionId — RequestIndex: при равенстве уступает поздняя. Зазор спереди — WallAxisGapMm линии.
    private static ChainFact Fact(Document doc, DimensionTextLayoutSession layout, DimensionPlacementRequest request, PlacementCandidate candidate)
    {
        XYZ direction = request.Line.Direction;
        XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(direction.X, direction.Y, 0));
        XYZ normal = XYZ.BasisZ.CrossProduct(along);
        List<WitnessFact> witnesses = [.. candidate.Faces.Select(face =>
        {
            WitnessFact fact = DimensionAnalysisCollector.Fact(face.Corners, along, normal, face.HostId, face.Host);
            string key = face.Reference.ConvertToStableRepresentation(doc);
            return fact with { CrossesLine = request.Source.CrossingFaceReferences.Contains(key) };
        })];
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

    private static void NoteGiven(Batch batch, PlacementCandidate placement, bool[] keep)
    {
        var owners = new SortedSet<int>();
        for (int k = 0; k < keep.Length; k++)
        {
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

    private static Line WithOverhang(Line line)
    {
        if (!line.IsBound)
        {
            return line;
        }

        double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        (XYZ start, XYZ end) = PlanarMath.ExtendEnds(startPoint, endPoint, overhangFt);
        XYZ overhangStart = new(start.X, start.Y, startPoint.Z);
        XYZ overhangEnd = new(end.X, end.Y, endPoint.Z);
        return Line.CreateBound(overhangStart, overhangEnd);
    }
}
