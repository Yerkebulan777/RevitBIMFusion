using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContour
{
    private const double GeometryTolerance = 1e-9;

    private static double MinTurnSin => DimensionThresholds.ContourMinTurnSin;
    private static double CollinearGap => UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static double CollinearPerp => UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
    private static double MaxExtension => UnitManager.MmToFoot(DimensionThresholds.ContourRayMaxExtensionMm);
    private static double FacadeExtendMax => UnitManager.MmToFoot(DimensionThresholds.ContourFacadeExtendMaxMm);
    private static double MaxParallelStubSin => Math.Sin(DimensionThresholds.ContourParallelStubMaxDeg * Math.PI / 180.0);
    private static double ParallelMaxSin => Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);
    private static double GuideMinWidth => UnitManager.MmToFoot(DimensionThresholds.PerimeterContourGuideMinWidthMm);
    private static double GuideMinLength => UnitManager.MmToFoot(DimensionThresholds.PerimeterContourGuideMinLengthMm);

    internal static List<DimLine> Build(
        IReadOnlyList<WallContourSourceSegment> rawWallSegments,
        IReadOnlyList<WallContourSourceSegment> rawColumnAxisSegments,
        View view,
        PlanHostSnapshot hosts,
        GridFloodFill? floodGrid)
    {
        // 1. Дуговые стены → описанные прямые стороны (чтобы слиться с примыкающими стенами).
        IReadOnlyList<WallContourSourceSegment> boxedWallSegments = WallContourCurveBoxer.BoxCurvedRuns(
            rawWallSegments,
            CollinearPerp,
            MinTurnSin,
            GeometryTolerance);
        IReadOnlyList<WallContourSourceSegment> guidedWallSegments = WallContourThickGuide.AlignThinToThick(
            boxedWallSegments,
            GuideMinWidth,
            CollinearPerp,
            ParallelMaxSin,
            CollinearGap);

        // 2. Слияние коллинеарных осей стен и колонн.
        IReadOnlyList<WallContourSourceSegment> sources = MergeContourSegments(guidedWallSegments, rawColumnAxisSegments);

        // 3. Сопряжение углов.
        WallContourBuildResult contour = WallContourRayCloser.Close(
            sources,
            MaxExtension,
            CollinearPerp,
            GeometryTolerance,
            MinTurnSin,
            MaxParallelStubSin,
            CollinearPerp);

        HashSet<long> droppedIds = [.. contour.Dropped.Select(static info => info.SourceId)];
        HashSet<long> blackStartIds = [.. contour.Edges
            .Where(static edge => edge.Kind == WallContourEdgeKind.Wall)
            .Select(static edge => edge.SourceId)];

        // 3a–3b. Fallback-сопряжение при незамкнутом контуре. Исключены: снятые, колонны
        // и дуги — SourceId с несколькими сегментами.
        HashSet<long> excludedIds =
        [
            .. droppedIds,
            .. rawColumnAxisSegments.Select(static segment => segment.SourceId),
            .. sources.GroupBy(static segment => segment.SourceId).Where(static group => group.Count() >= 2).Select(static group => group.Key),
        ];

        List<WallContourSourceSegment> wallStitchSources =
            [.. sources.Where(source => blackStartIds.Contains(source.SourceId) && !excludedIds.Contains(source.SourceId))];
        contour = TryStitchFallback(contour, wallStitchSources, FacadeExtendMax) ?? contour;

        List<WallContourSourceSegment> keptStitchSources = [.. sources.Where(source => !droppedIds.Contains(source.SourceId))];
        contour = TryStitchFallback(contour, keptStitchSources, MaxExtension) ?? contour;

        // 3c. Наружная грань + замыкание углов — ДО сбора Id (пробник снимается с итоговой линии).
        IReadOnlyList<PerimeterEdgeOuterFace.OuterEdge> outerEdges = PerimeterEdgeOuterFace.Apply(
            contour.Edges,
            guidedWallSegments,
            floodGrid,
            CollinearPerp,
            MinTurnSin,
            GuideMinWidth,
            GuideMinLength);

        // 4. Revit-линии валидных сторон контура.
        double elevation = hosts.CutElevation;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        return ToRevitDimLines(outerEdges, view, hosts, elevation, shortCurveTolerance);
    }

    private static WallContourBuildResult? TryStitchFallback(
        WallContourBuildResult contour,
        IReadOnlyList<WallContourSourceSegment> stitchSources,
        double maxExtension)
    {
        if (contour.FailureReason is null)
        {
            return null;
        }

        var preferredStartIds = new HashSet<long>(
            contour.Edges
                .Where(edge => edge.Kind == WallContourEdgeKind.Wall)
                .Select(edge => edge.SourceId));
        if (preferredStartIds.Count == 0)
        {
            preferredStartIds = [.. stitchSources.Select(source => source.SourceId)];
        }

        WallContourBuildResult? stitched = WallContourTipStitcher.TryStitch(
            stitchSources,
            maxExtension,
            GeometryTolerance,
            preferredStartIds,
            MinTurnSin);

        return stitched is null ? null : (stitched with { Dropped = contour.Dropped });
    }

    private static IReadOnlyList<WallContourSourceSegment> MergeContourSegments(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments)
    {
        if (wallSegments.Count == 0 && columnAxisSegments.Count == 0)
        {
            return [];
        }

        return WallContourSegmentMerger.MergeCollinearOverlapping(
            [.. wallSegments, .. columnAxisSegments],
            CollinearPerp,
            CollinearGap,
            GeometryTolerance,
            GuideMinWidth);
    }

    private static List<DimLine> ToRevitDimLines(
        IReadOnlyList<PerimeterEdgeOuterFace.OuterEdge> edges,
        View view,
        PlanHostSnapshot hosts,
        double elevation,
        double shortCurveTolerance)
    {
        var lines = new List<DimLine>(edges.Count);
        var probe = new RoomBoundaryElementProbe.Probe(hosts);

        foreach ((WallContourEdge edge, XYZ outward, IReadOnlyList<long> layerIds) in edges)
        {
            if (!IsParallelToWall(edge))
            {
                continue;
            }

            if (TryCreateLine(edge.Start, edge.End, elevation, shortCurveTolerance, out Line? line))
            {
                RoomLineCornerJoin.AxisSpan span = SpanOf(edge.Start, edge.End, outward);
                lines.Add(ToDimLine(line!, span, edge, layerIds, view, probe));
            }
        }

        AdoptCornerIds(lines, probe, view);
        return lines;
    }

    // Середина части хорды не покрывает вершину: поперечная стена угла иначе не попадает в размер.
    private static void AdoptCornerIds(List<DimLine> lines, RoomBoundaryElementProbe.Probe probe, View view)
    {
        var segments = new DimensionLineIds.BoundSegment[lines.Count];
        var cornerIds = new HashSet<ElementId>[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            Line geometry = lines[index].RequireGeometry();
            segments[index] = new(geometry.GetEndPoint(0), geometry.GetEndPoint(1), 0);
            cornerIds[index] = [];
        }

        DimensionLineIds.NeighborEndIndex neighbors = new(segments);
        for (int index = 0; index < lines.Count; index++)
        {
            Adopt(index, segments[index].Start);
            Adopt(index, segments[index].End);
        }

        for (int index = 0; index < lines.Count; index++)
        {
            if (cornerIds[index].Count == 0)
            {
                continue;
            }

            DimLine adopted = lines[index].WithAdoptedBoundaryElementIds(cornerIds[index], "corner");
            if (ReferenceEquals(adopted, lines[index]))
            {
                continue;
            }

            var ids = new SortedSet<long>(adopted.BoundaryElementIds.Select(ElementIdHelper.GetRaw));
            lines[index] = (adopted with { DimensionElementIds = [.. ids] }).WithBoundaryWeight(view);
        }

        void Adopt(int index, XYZ point)
        {
            neighbors.CollectNear(point, hit =>
            {
                if (!DimensionLineIds.IsCornerAt(segments[index], segments[hit], point))
                {
                    return;
                }

                DimensionLineIds.BoundSegment segment = segments[index];
                foreach (ElementId id in probe.Intersecting(point, [segment.Start, segment.End]))
                {
                    cornerIds[index].Add(id);
                    cornerIds[hit].Add(id);
                }
            });
        }
    }

    private static bool IsParallelToWall(WallContourEdge edge)
    {
        if (edge.Kind != WallContourEdgeKind.Wall)
        {
            return true;
        }

        XYZ delta = edge.End - edge.Start;
        double length = delta.GetLength();
        double maxDeviation = ParallelMaxSin * length;
        double crossAbs = Math.Abs(PlanarMath.CrossZ(edge.WallDirection, delta));
        return length > GeometryTolerance && crossAbs <= maxDeviation;
    }

    // Те же части хорды, что у помещения. Сегментов нет: уникальные Id — AdoptedBoundaryElementIds.
    // Вес — лучший по этому списку. SourceId остаётся хостом, если его вес не хуже.
    private static DimLine ToDimLine(
        Line line,
        RoomLineCornerJoin.AxisSpan span,
        WallContourEdge edge,
        IReadOnlyList<long> layerIds,
        View view,
        RoomBoundaryElementProbe.Probe probe)
    {
        long source = edge.Kind == WallContourEdgeKind.GapConnector ? 0 : edge.SourceId;
        // Перемычка разрыва своей стены не имеет: слои пакета ей не передаются.
        var ids = new HashSet<ElementId>();
        var why = new Dictionary<long, string>();
        if (source != 0)
        {
            Take(source, "contour");
            foreach (long layer in layerIds)
            {
                Take(layer, "contour");
            }
        }

        foreach ((XYZ _, XYZ _, ElementId id) in probe.Pieces(line.GetEndPoint(0), line.GetEndPoint(1)))
        {
            if (id != ElementId.InvalidElementId)
            {
                Take(ElementIdHelper.GetRaw(id), "probe");
            }
        }

        return new DimLine(
            span.Direction,
            span.Perpendicular,
            span.AlongMin,
            span.AlongMax,
            span.PerpOffset,
            [])
        {
            Weight = BoundaryWeight.Auxiliary,
            PerimeterHostId = source,
            AdoptedBoundaryElementIds = [.. ids],
            AdoptedWhy = why,
            DimensionElementIds = [.. ids.Select(ElementIdHelper.GetRaw).OrderBy(static raw => raw)],
            Geometry = line,
            TraceId = DimLineJournal.NextId(),
        }.WithBoundaryWeight(view);

        void Take(long raw, string reason)
        {
            if (raw == 0 || !ids.Add(ElementIdHelper.Create(raw)))
            {
                return;
            }

            why[raw] = reason;
        }
    }

    // Perpendicular — наружу здания (PerimeterEdgeOuterFace.OutwardNormal).
    private static RoomLineCornerJoin.AxisSpan SpanOf(XYZ start, XYZ end, XYZ outward)
    {
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            return new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, 0, 0);
        }

        XYZ direction = delta.Normalize();
        XYZ perpendicular = PerimeterEdgeOuterFace.OutwardNormal(direction, outward);
        return new RoomLineCornerJoin.AxisSpan(
            direction,
            perpendicular,
            start.DotProduct(direction),
            end.DotProduct(direction),
            start.DotProduct(perpendicular));
    }

    private static bool TryCreateLine(
        XYZ startPoint,
        XYZ endPoint,
        double elevation,
        double shortCurveTolerance,
        out Line? line)
    {
        line = null;
        XYZ start = new(startPoint.X, startPoint.Y, elevation);
        XYZ end = new(endPoint.X, endPoint.Y, elevation);

        if (!XYZ.IsWithinLengthLimits(start) || !XYZ.IsWithinLengthLimits(end))
        {
            return false;
        }

        if (start.DistanceTo(end) < shortCurveTolerance)
        {
            return false;
        }

        line = Line.CreateBound(start, end);
        return true;
    }
}
