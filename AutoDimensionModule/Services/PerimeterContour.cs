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

        var columnIds = new HashSet<long>();
        foreach (WallContourSourceSegment segment in rawColumnAxisSegments)
        {
            _ = columnIds.Add(segment.SourceId);
        }

        var arcIds = new HashSet<long>();
        var segmentCounts = new Dictionary<long, int>();
        foreach (WallContourSourceSegment segment in sources)
        {
            segmentCounts[segment.SourceId] = segmentCounts.TryGetValue(segment.SourceId, out int count) ? count + 1 : 1;
        }
        foreach (KeyValuePair<long, int> kvp in segmentCounts)
        {
            if (kvp.Value >= 2)
            {
                _ = arcIds.Add(kvp.Key);
            }
        }

        var droppedIds = new HashSet<long>();
        foreach (WallContourDroppedInfo info in contour.Dropped)
        {
            _ = droppedIds.Add(info.SourceId);
        }

        var blackStartIds = new HashSet<long>();
        foreach (WallContourEdge edge in contour.Edges)
        {
            if (edge.Kind == WallContourEdgeKind.Wall)
            {
                _ = blackStartIds.Add(edge.SourceId);
            }
        }

        // 3a–3b. Fallback-сопряжение при незамкнутом контуре.
        var excludedIds = new HashSet<long>();
        foreach (long id in droppedIds)
        {
            _ = excludedIds.Add(id);
        }
        foreach (long id in columnIds)
        {
            _ = excludedIds.Add(id);
        }
        foreach (long id in arcIds)
        {
            _ = excludedIds.Add(id);
        }

        var filteredSources1 = new List<WallContourSourceSegment>();
        foreach (WallContourSourceSegment source in sources)
        {
            if (blackStartIds.Contains(source.SourceId) && !excludedIds.Contains(source.SourceId))
            {
                filteredSources1.Add(source);
            }
        }

        contour = TryStitchFallback(contour, filteredSources1, FacadeExtendMax) ?? contour;

        var filteredSources2 = new List<WallContourSourceSegment>();
        foreach (WallContourSourceSegment source in sources)
        {
            if (!droppedIds.Contains(source.SourceId))
            {
                filteredSources2.Add(source);
            }
        }

        contour = TryStitchFallback(contour, filteredSources2, MaxExtension) ?? contour;

        // 3c. Наружная грань + замыкание углов — ДО сбора Id (Outline снимается с итоговой линии).
        IReadOnlyList<WallContourEdge> outerEdges = PerimeterEdgeOuterFace.Apply(
            contour.Edges,
            guidedWallSegments,
            floodGrid,
            CollinearPerp,
            MinTurnSin,
            GuideMinWidth);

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

        var combined = new List<WallContourSourceSegment>(wallSegments.Count + columnAxisSegments.Count);
        combined.AddRange(wallSegments);
        combined.AddRange(columnAxisSegments);

        return WallContourSegmentMerger.MergeCollinearOverlapping(
            combined,
            CollinearPerp,
            CollinearGap,
            GeometryTolerance,
            GuideMinWidth);
    }

    private static List<DimLine> ToRevitDimLines(
        IReadOnlyList<WallContourEdge> edges,
        View view,
        PlanHostSnapshot hosts,
        double elevation,
        double shortCurveTolerance)
    {
        var lines = new List<DimLine>(edges.Count);

        foreach (WallContourEdge edge in edges)
        {
            if (!IsParallelToWall(edge))
            {
                continue;
            }

            if (TryCreateLine(edge.Start, edge.End, elevation, shortCurveTolerance, out Line? line))
            {
                RoomLineCornerJoin.AxisSpan span = SpanOf(edge.Start, edge.End);
                lines.Add(ToDimLine(line!, span, hosts, edge, view));
            }
        }

        return lines;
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

    // Id стороны — только коллизия с Outline-полосой линии. В углах Id соседей совпадают (дубли).
    private static DimLine ToDimLine(
        Line line,
        RoomLineCornerJoin.AxisSpan span,
        PlanHostSnapshot hosts,
        WallContourEdge edge,
        View view)
    {
        double pad = UnitManager.MmToFoot(DimensionThresholds.DimensionIdOutlineMm);
        IReadOnlyList<long> ids = hosts.CollectOutlineIds(span, pad);
        return new DimLine(
            span.Direction,
            span.Perpendicular,
            span.AlongMin,
            span.AlongMax,
            span.PerpOffset,
            [])
        {
            PerimeterWeight = WeightOf(edge, view),
            DimensionElementIds = ids,
            Geometry = line,
            TraceId = DimLineJournal.NextId(),
        };
    }

    // Замыкание разрыва не имеет стены. Остальное — тот же разбор, что наружная грань помещения.
    private static BoundaryWeight WeightOf(WallContourEdge edge, View view) =>
        edge.Kind == WallContourEdgeKind.GapConnector
            ? BoundaryWeight.Auxiliary
            : BoundaryWeightResolver.Resolve(
                view.Document.GetElement(ElementIdHelper.Create(edge.SourceId)),
                view);

    private static RoomLineCornerJoin.AxisSpan SpanOf(XYZ start, XYZ end)
    {
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            return new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, 0, 0);
        }

        XYZ direction = delta.Normalize();
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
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
