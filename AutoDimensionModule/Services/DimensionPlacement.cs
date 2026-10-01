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
    private sealed record PlacementCandidate(XYZ Direction, double Length, int RequestIndex)
    {
        public List<PlanLineDimensioner.PickedFace> Faces { get; init; } = [];

        // Кому отдана грань Faces[k]: Chain — RequestIndex владельца, Witness — номер его грани. null — своя.
        public LedgerOwner?[] Owners { get; init; } = [];

        public bool Gives => Owners.Any(static owner => owner is not null);

        public double Density { get; init; }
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

        Document doc = view.Document;
        var placed = new HashSet<string>?[candidates.Count];
        var created = new List<(DimLine Source, Dimension Dimension)>();
        foreach (PlacementCandidate placement in perimeter.Concat(horizontal).Concat(vertical))
        {
            DimensionPlacementRequest request = batch.Requests[placement.RequestIndex];
            List<Reference> references = Kept(doc, batch, candidates, placement, placed);
            if (PlanLineDimensioner.TryCreateDimension(view, request.DimensionLine, references, request.Type) is Dimension dimension)
            {
                placed[placement.RequestIndex] = [.. dimension.References.Cast<Reference>().Select(reference => reference.ConvertToStableRepresentation(doc))];
                layout.Remember(dimension, request.Layout);
                created.Add((request.Source, dimension));
                DimLineJournal.NoteDimension(request.Source, ElementIdHelper.GetRaw(dimension.Id));
            }
        }

        return created;
    }

    private static Batch Build(IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        var placements = new List<PlacementCandidate>(perimeterLines.Count + roomLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        foreach (DimLine contourLine in perimeterLines)
        {
            Line geometry = contourLine.RequireGeometry();
            Append(placements, requests, contourLine, geometry, geometry.Length);
        }

        foreach (DimLine roomLine in roomLines)
        {
            if (roomLine.TryToLine(PlanDimensionSettings.CutZ) is not Line dimLine)
            {
                continue;
            }

            Append(placements, requests, roomLine, dimLine, roomLine.Length);
        }

        return new Batch(placements, requests);
    }

    // Порядок — по плотности references, не по числу Id.
    private static void Append(
        List<PlacementCandidate> placements,
        List<DimensionPlacementRequest> requests,
        DimLine line,
        Line geometry,
        double length)
    {
        IReadOnlyList<long> bound = RoomLineDimensionIdCollector.CollectBoundElementIds(line);
        XYZ direction = geometry.Direction;
        placements.Add(new PlacementCandidate(
            new XYZ(direction.X, direction.Y, 0),
            length,
            requests.Count));
        requests.Add(new DimensionPlacementRequest(
            geometry,
            bound,
            ForDirection(direction),
            new TextLayoutChainAxes(direction, line.ShiftNormal),
            WithOverhang(geometry),
            line));
    }

    private static DimensionType ForDirection(XYZ direction)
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
            return candidate with { Faces = PlanLineDimensioner.CollectReferences(view, request.Line, request.Ids, cache) };
        })];

    // Общая грань — у одной цепочки (ReferenceLedger). Факты — как у шага 16 Анализ, подписи — шириной рамки раскладки.
    private static List<PlacementCandidate> WithOwners(DimensionTextLayoutSession layout, Batch batch, List<PlacementCandidate> candidates)
    {
        LedgerOwner?[][] owners = ReferenceLedger.Assign([.. candidates.Select(candidate => Fact(layout, batch.Requests[candidate.RequestIndex], candidate))]);
        return [.. candidates.Select((candidate, i) => candidate with
        {
            Owners = owners[i],
            Density = DimensionReferenceDensity.PerMetre(owners[i].Count(static owner => owner is null), UnitManager.FootToWholeMm(candidate.Length)),
        })];
    }

    // DimensionId — RequestIndex: при равенстве уступает поздняя. Зазор спереди — WallGapMm линии.
    private static ChainFact Fact(DimensionTextLayoutSession layout, DimensionPlacementRequest request, PlacementCandidate candidate)
    {
        XYZ direction = request.Line.Direction;
        XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(direction.X, direction.Y, 0));
        XYZ normal = XYZ.BasisZ.CrossProduct(along);
        List<WitnessFact> witnesses = [.. candidate.Faces.Select(face => DimensionAnalysisCollector.Fact(face.Corners, along, normal, face.HostId, face.Host))];
        TextGlyphMetrics glyph = layout.Glyphs(request.Type);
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
            request.Source.WallGapMm,
            BackGapMm: 0,
            BeyondGapMm: 0,
            Room: string.Empty,
            RoomAreaM2: 0);
    }

    // Грань отдаётся, только если уже стоит в созданном размере владельца: иначе остаётся — дубль лучше потери.
    private static List<Reference> Kept(
        Document doc,
        Batch batch,
        IReadOnlyList<PlacementCandidate> candidates,
        PlacementCandidate placement,
        HashSet<string>?[] placed)
    {
        var kept = new List<Reference>(placement.Faces.Count);
        var owners = new SortedSet<int>();
        for (int k = 0; k < placement.Faces.Count; k++)
        {
            if (placement.Owners[k] is LedgerOwner owner
                && placed[owner.Chain] is HashSet<string> references
                && references.Contains(candidates[owner.Chain].Faces[owner.Witness].Reference.ConvertToStableRepresentation(doc)))
            {
                owners.Add(batch.Requests[owner.Chain].Source.TraceId);
                continue;
            }

            kept.Add(placement.Faces[k].Reference);
        }

        DimLine source = batch.Requests[placement.RequestIndex].Source;
        if (owners.Count > 0 && source.TraceId != 0)
        {
            DimLineJournal.Note("#" + source.TraceId + " ledger gave " + (placement.Faces.Count - kept.Count) + " to " + string.Join(" ", owners.Select(static id => "#" + id)));
        }

        return kept;
    }

    // Отдающие — после владельцев, иначе отдать нечего. Дальше плотнее на метр — раньше; при равенстве — порядок в Batch.
    private static int Denser(PlacementCandidate first, PlacementCandidate second)
    {
        int gives = first.Gives.CompareTo(second.Gives);
        if (gives != 0)
        {
            return gives;
        }

        int compared = second.Density.CompareTo(first.Density);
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
