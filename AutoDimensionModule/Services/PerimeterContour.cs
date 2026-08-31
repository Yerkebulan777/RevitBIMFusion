using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContour
{
    private const double GeometryTolerance = 1e-9;

    private static readonly double _collinearPerp = UnitManager.MmToFoot(DimensionThresholds.ContourCollinearPerpMm);
    private static readonly double _collinearGap = UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm);
    private static readonly double _maxExtension = UnitManager.MmToFoot(DimensionThresholds.ContourRayMaxExtensionMm);
    private static readonly double _facadeExtendMax = UnitManager.MmToFoot(DimensionThresholds.ContourFacadeExtendMaxMm);
    private static readonly double _minTurnSin = DimensionThresholds.ContourMinTurnSin;
    private static readonly double _maxParallelStubSin = Math.Sin(DimensionThresholds.ContourParallelStubMaxDeg * Math.PI / 180.0);
    private static readonly double _parallelMaxSin = Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);
    private static readonly double _guideMinWidth = UnitManager.MmToFoot(DimensionThresholds.PerimeterContourGuideMinWidthMm);

    internal sealed record ContourLine(Line Geometry, IReadOnlyList<long> DimensionElementIds)
    {
        internal XYZ OutwardNormal { get; init; } = XYZ.Zero;

        // BoundId ∪ оси вдоль (до Outline-полосы) — вход сортировки DimensionPlacer.
        internal IReadOnlyList<long> BoundElementIds { get; init; } = [];
    }

    internal sealed record BuildResult(
        List<ContourLine> ContourLines,
        List<ContourLine> HangLines);

    internal static BuildResult Build(
        IReadOnlyList<WallContourSourceSegment> rawWallSegments,
        IReadOnlyList<WallContourSourceSegment> rawColumnAxisSegments,
        View view,
        PlanHostSnapshot hosts)
    {
        // 1. Дуговые стены → описанные прямые стороны (чтобы слиться с примыкающими стенами).
        IReadOnlyList<WallContourSourceSegment> boxedWallSegments = WallContourCurveBoxer.BoxCurvedRuns(
            rawWallSegments,
            _collinearPerp,
            _minTurnSin,
            GeometryTolerance);
        IReadOnlyList<WallContourSourceSegment> guidedWallSegments = WallContourThickGuide.AlignThinToThick(
            boxedWallSegments,
            _guideMinWidth,
            _collinearPerp,
            _parallelMaxSin,
            _collinearGap);

        // 2. Слияние коллинеарных осей стен и колонн.
        IReadOnlyList<WallContourSourceSegment> sources = MergeContourSegments(guidedWallSegments, rawColumnAxisSegments);
        IReadOnlyList<DimensionLineIds.SourceAxis> sourceAxes = ToSourceAxes(guidedWallSegments, rawColumnAxisSegments);

        // 3. Сопряжение углов.
        WallContourBuildResult contour = WallContourRayCloser.Close(
            sources,
            _maxExtension,
            _collinearPerp,
            GeometryTolerance,
            _minTurnSin,
            _maxParallelStubSin,
            _collinearPerp);

        var columnIds = new HashSet<long>();
        foreach (var segment in rawColumnAxisSegments)
        {
            columnIds.Add(segment.SourceId);
        }
        
        var arcIds = new HashSet<long>();
        var segmentCounts = new Dictionary<long, int>();
        foreach (var segment in sources)
        {
            if (segmentCounts.TryGetValue(segment.SourceId, out int count))
            {
                segmentCounts[segment.SourceId] = count + 1;
            }
            else
            {
                segmentCounts[segment.SourceId] = 1;
            }
        }
        foreach (var kvp in segmentCounts)
        {
            if (kvp.Value >= 2)
            {
                arcIds.Add(kvp.Key);
            }
        }
        
        var droppedIds = new HashSet<long>();
        foreach (var info in contour.Dropped)
        {
            droppedIds.Add(info.SourceId);
        }
        
        var blackStartIds = new HashSet<long>();
        foreach (var edge in contour.Edges)
        {
            if (edge.Kind == WallContourEdgeKind.Wall)
            {
                blackStartIds.Add(edge.SourceId);
            }
        }

        // 3a–3b. Fallback-сопряжение при незамкнутом контуре.
        var excludedIds = new HashSet<long>();
        foreach (var id in droppedIds)
        {
            excludedIds.Add(id);
        }
        foreach (var id in columnIds)
        {
            excludedIds.Add(id);
        }
        foreach (var id in arcIds)
        {
            excludedIds.Add(id);
        }
        
        var filteredSources1 = new List<WallContourSourceSegment>();
        foreach (var source in sources)
        {
            if (blackStartIds.Contains(source.SourceId) && !excludedIds.Contains(source.SourceId))
            {
                filteredSources1.Add(source);
            }
        }
        
        contour = TryStitchFallback(contour, filteredSources1, _facadeExtendMax) ?? contour;

        var filteredSources2 = new List<WallContourSourceSegment>();
        foreach (var source in sources)
        {
            if (!droppedIds.Contains(source.SourceId))
            {
                filteredSources2.Add(source);
            }
        }
        
        contour = TryStitchFallback(contour, filteredSources2, _maxExtension) ?? contour;

        // 4. Revit-линии (валидные стороны + оси висящих участков).
        double elevation = view.Origin.Z;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        List<ContourLine> contourLines = ToRevitContourLines(
            contour.Edges, sourceAxes, hosts, elevation, shortCurveTolerance);

        var drawableHangsList = new List<WallContourHangInfo>();
        foreach (var hang in contour.Hangs)
        {
            if (!columnIds.Contains(hang.SourceId) && !arcIds.Contains(hang.SourceId))
            {
                drawableHangsList.Add(hang);
            }
        }

        List<ContourLine> hangLines = ToRevitHangLines(sources, drawableHangsList, sourceAxes, elevation, shortCurveTolerance);

        return new BuildResult(contourLines, hangLines);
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
            _minTurnSin);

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
            _collinearPerp,
            _collinearGap,
            GeometryTolerance,
            _guideMinWidth);
    }

    private static List<ContourLine> ToRevitContourLines(
        IReadOnlyList<WallContourEdge> edges,
        IReadOnlyList<DimensionLineIds.SourceAxis> sources,
        PlanHostSnapshot hosts,
        double elevation,
        double shortCurveTolerance)
    {
        var lines = new List<ContourLine>(edges.Count);

        foreach (WallContourEdge edge in edges)
        {
            if (!IsParallelToWall(edge))
            {
                continue;
            }

            if (TryCreateLine(edge.Start, edge.End, elevation, shortCurveTolerance, out Line? line))
            {
                lines.Add(ToContourLine(line!, SpanOf(edge.Start, edge.End), edge.SourceId, sources, hosts));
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

        TopologyPoint delta = edge.End - edge.Start;
        double length = delta.Length;

        return length > GeometryTolerance && Math.Abs(edge.WallDirection.Cross(delta)) <= _parallelMaxSin * length;
    }

    private static List<ContourLine> ToRevitHangLines(
        IReadOnlyList<WallContourSourceSegment> mergedSources,
        IReadOnlyList<WallContourHangInfo> hangs,
        IReadOnlyList<DimensionLineIds.SourceAxis> sourceAxes,
        double elevation,
        double shortCurveTolerance)
    {
        if (hangs.Count == 0)
        {
            return [];
        }

        var hangIds = new HashSet<long>();
        foreach (WallContourHangInfo hang in hangs)
        {
            _ = hangIds.Add(hang.SourceId);
        }

        var hangLines = new List<ContourLine>(hangIds.Count);

        foreach (WallContourSourceSegment source in mergedSources)
        {
            if (!hangIds.Contains(source.SourceId))
            {
                continue;
            }

            if (TryCreateLine(source.Start, source.End, elevation, shortCurveTolerance, out Line? line))
            {
                hangLines.Add(ToContourLine(line!, SpanOf(source.Start, source.End), source.SourceId, sourceAxes, hosts: null));
            }
        }

        return hangLines;
    }

    private static IReadOnlyList<DimensionLineIds.SourceAxis> ToSourceAxes(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments)
    {
        var axes = new List<DimensionLineIds.SourceAxis>(wallSegments.Count + columnAxisSegments.Count);
        AddSourceAxes(axes, wallSegments);
        AddSourceAxes(axes, columnAxisSegments);
        return axes;
    }

    private static void AddSourceAxes(
        List<DimensionLineIds.SourceAxis> axes,
        IReadOnlyList<WallContourSourceSegment> segments)
    {
        foreach (WallContourSourceSegment segment in segments)
        {
            TopologyPoint delta = segment.End - segment.Start;
            double length = delta.Length;
            if (length <= GeometryTolerance)
            {
                continue;
            }

            axes.Add(new DimensionLineIds.SourceAxis(
                TopologyXyz.ToXyz(segment.Start),
                TopologyXyz.ToXyz(delta / length),
                length,
                segment.SourceId));
        }
    }

    private static ContourLine ToContourLine(Line line, RoomLineCornerJoin.AxisSpan span, long boundId, IReadOnlyList<DimensionLineIds.SourceAxis> sources, PlanHostSnapshot? hosts)
    {
        long[] boundIds = boundId == 0 ? [] : [boundId];
        IReadOnlyList<long> along = DimensionLineIds.CollectAlong(span, boundIds, sources, _collinearPerp);
        if (hosts is null)
        {
            return new ContourLine(line, along) { BoundElementIds = along };
        }

        double pad = UnitManager.MmToFoot(DimensionThresholds.DimensionIdOutlineMm);
        IReadOnlyList<long> ids = DimensionLineIds.WithOutline(along, span, pad, hosts.CollectOutlineIds);
        return new ContourLine(line, ids) { BoundElementIds = along };
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(TopologyPoint start, TopologyPoint end)
    {
        XYZ startXyz = TopologyXyz.ToXyz(start);
        XYZ endXyz = TopologyXyz.ToXyz(end);
        XYZ delta = endXyz - startXyz;
        if (delta.IsZeroLength())
        {
            return new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, 0, 0);
        }

        XYZ direction = delta.Normalize();
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        return new RoomLineCornerJoin.AxisSpan(
            direction,
            perpendicular,
            startXyz.DotProduct(direction),
            endXyz.DotProduct(direction),
            startXyz.DotProduct(perpendicular));
    }

    private static bool TryCreateLine(
        TopologyPoint startPoint,
        TopologyPoint endPoint,
        double elevation,
        double shortCurveTolerance,
        out Line? line)
    {
        line = null;
        XYZ start = TopologyXyz.ToXyz(startPoint, elevation);
        XYZ end = TopologyXyz.ToXyz(endPoint, elevation);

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
