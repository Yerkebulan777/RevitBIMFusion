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
        IReadOnlyList<PerimeterLineDimensionIds.SourceAxis> sourceAxes = ToSourceAxes(guidedWallSegments, rawColumnAxisSegments);

        // 3. Сопряжение углов.
        WallContourBuildResult contour = WallContourRayCloser.Close(
            sources,
            _maxExtension,
            _collinearPerp,
            GeometryTolerance,
            _minTurnSin,
            _maxParallelStubSin,
            _collinearPerp);

        var columnIds = new HashSet<long>(rawColumnAxisSegments.Count);
        foreach (var segment in rawColumnAxisSegments)
            columnIds.Add(segment.SourceId);
        
        var arcIds = new HashSet<long>();
        var segmentCounts = new Dictionary<long, int>();
        foreach (var segment in sources)
        {
            if (segmentCounts.TryGetValue(segment.SourceId, out int count))
                segmentCounts[segment.SourceId] = count + 1;
            else
                segmentCounts[segment.SourceId] = 1;
        }
        foreach (var kvp in segmentCounts)
        {
            if (kvp.Value >= 2)
                arcIds.Add(kvp.Key);
        }
        
        var droppedIds = new HashSet<long>(contour.Dropped.Count);
        foreach (var info in contour.Dropped)
            droppedIds.Add(info.SourceId);
        
        var blackStartIds = new HashSet<long>();
        foreach (var edge in contour.Edges)
        {
            if (edge.Kind == WallContourEdgeKind.Wall)
                blackStartIds.Add(edge.SourceId);
        }

        // 3a–3b. Fallback-сопряжение при незамкнутом контуре.
        var excludedIds = new HashSet<long>(droppedIds.Count + columnIds.Count + arcIds.Count);
        foreach (var id in droppedIds)
            excludedIds.Add(id);
        foreach (var id in columnIds)
            excludedIds.Add(id);
        foreach (var id in arcIds)
            excludedIds.Add(id);
        
        var filteredSources1 = new List<WallContourSourceSegment>();
        foreach (var source in sources)
        {
            if (blackStartIds.Contains(source.SourceId) && !excludedIds.Contains(source.SourceId))
                filteredSources1.Add(source);
        }
        
        contour = TryStitchFallback(contour, filteredSources1, _facadeExtendMax) ?? contour;

        var filteredSources2 = new List<WallContourSourceSegment>();
        foreach (var source in sources)
        {
            if (!droppedIds.Contains(source.SourceId))
                filteredSources2.Add(source);
        }
        
        contour = TryStitchFallback(contour, filteredSources2, _maxExtension) ?? contour;

        // 4. Revit-линии (валидные стороны + оси висящих участков).
        double elevation = view.Origin.Z;
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;
        IReadOnlyList<DimensionIdSearchHost> searchHosts = hosts.ToSearchHosts();

        List<ContourLine> contourLines = ToRevitContourLines(
            contour.Edges, sourceAxes, searchHosts, elevation, shortCurveTolerance);
        
        var drawableHangsList = new List<WallContourHangInfo>();
        foreach (var hang in contour.Hangs)
        {
            if (!columnIds.Contains(hang.SourceId) && !arcIds.Contains(hang.SourceId))
                drawableHangsList.Add(hang);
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
        IReadOnlyList<PerimeterLineDimensionIds.SourceAxis> sources,
        IReadOnlyList<DimensionIdSearchHost> hosts,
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
                lines.Add(new ContourLine(line!, CollectIds(edge.Start, edge.End, edge.SourceId, sources, hosts)));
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
        IReadOnlyList<PerimeterLineDimensionIds.SourceAxis> sourceAxes,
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
                hangLines.Add(new ContourLine(line!, CollectIds(source.Start, source.End, source.SourceId, sourceAxes, [])));
            }
        }

        return hangLines;
    }

    private static IReadOnlyList<PerimeterLineDimensionIds.SourceAxis> ToSourceAxes(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        IReadOnlyList<WallContourSourceSegment> columnAxisSegments)
    {
        var axes = new List<PerimeterLineDimensionIds.SourceAxis>(wallSegments.Count + columnAxisSegments.Count);
        AddSourceAxes(axes, wallSegments);
        AddSourceAxes(axes, columnAxisSegments);
        return axes;
    }

    private static void AddSourceAxes(
        List<PerimeterLineDimensionIds.SourceAxis> axes,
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

            axes.Add(new PerimeterLineDimensionIds.SourceAxis(segment.Start, delta / length, length, segment.SourceId));
        }
    }

    private static IReadOnlyList<long> CollectIds(
        TopologyPoint start,
        TopologyPoint end,
        long boundId,
        IReadOnlyList<PerimeterLineDimensionIds.SourceAxis> sources,
        IReadOnlyList<DimensionIdSearchHost> hosts)
    {
        long[] boundIds = boundId == 0 ? [] : [boundId];
        RoomLineCornerJoin.AxisSpan span = SpanOf(start, end);
        IReadOnlyList<long> along = PerimeterLineDimensionIds.Collect(span, boundIds, sources, _collinearPerp);
        var ids = new SortedSet<long>(along);
        foreach (long id in CollectOutlineIds(start, end, hosts))
        {
            _ = ids.Add(id);
        }

        return [.. ids];
    }

    private static IReadOnlyList<long> CollectOutlineIds(
        TopologyPoint start,
        TopologyPoint end,
        IReadOnlyList<DimensionIdSearchHost> hosts)
    {
        if (hosts.Count == 0)
        {
            return [];
        }

        double pad = UnitManager.MmToFoot(DimensionThresholds.PerimeterCornerOutlineMm);
        RoomLineCornerJoin.AxisSpan span = SpanOf(start, end);
        DimensionTextSearchArea area = DimensionTextSearchArea.FromLine(
            RoomLineCornerJoin.PointAt(span, span.AlongMin),
            RoomLineCornerJoin.PointAt(span, span.AlongMin),
            pad,
            pad);

        var ids = new SortedSet<long>();
        foreach (DimensionIdSearchHost host in hosts)
        {
            if (host.Hits(area, span.Direction))
            {
                _ = ids.Add(host.Id);
            }
        }

        return [.. ids];
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(TopologyPoint start, TopologyPoint end)
    {
        TopologyPoint delta = end - start;
        TopologyPoint direction = delta.Normalize();
        var perpendicular = new TopologyPoint(-direction.Y, direction.X);
        return new RoomLineCornerJoin.AxisSpan(
            direction,
            perpendicular,
            start.Dot(direction),
            end.Dot(direction),
            start.Dot(perpendicular));
    }

    private static bool TryCreateLine(
        TopologyPoint startPoint,
        TopologyPoint endPoint,
        double elevation,
        double shortCurveTolerance,
        out Line? line)
    {
        line = null;
        var start = new XYZ(startPoint.X, startPoint.Y, elevation);
        var end = new XYZ(endPoint.X, endPoint.Y, elevation);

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
