using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(TextOutlineSizing sizing, PlanHostSnapshot hosts, List<TextOutline> _placedTextOutlines, ILogger? logger)
{
    private static readonly double AlongMarginFt = UnitManager.MmToFoot(1500);
    private static readonly double PerpendicularMarginFt = UnitManager.MmToFoot(3000);

    internal void Place(Dimension dimension, DimensionTextLayoutContext context)
    {
        if (!TryBuildLine(dimension, context, out DimensionTextLayoutLine line, out IReadOnlyList<DimensionSegment?> segments, out DimensionTextSearchArea searchArea))
        {
            return;
        }

        TopologyPoint along = TopologyXyz.ToTopologyPoint(context.Along);
        IReadOnlyList<PlanElementOutline> nearbyElements = hosts.CollectObstacles(along, searchArea);
        int chainStartIndex = _placedTextOutlines.Count;
        IReadOnlyList<TextOutline> foreignTexts = searchArea.CollectForeignTextObstacles(_placedTextOutlines, chainStartIndex);
        var nearbyTexts = new List<TextOutline>(foreignTexts.Count + line.Segments.Count);

        foreach (DimensionTextLayoutTarget target in DimensionTextLayoutPlanner.CreateTargets(line, sizing))
        {
            nearbyTexts.Clear();
            nearbyTexts.AddRange(foreignTexts);
            for (int i = chainStartIndex; i < _placedTextOutlines.Count; i++)
            {
                nearbyTexts.Add(_placedTextOutlines[i]);
            }

            DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(
                line, target, sizing, nearbyElements, nearbyTexts);
            Write(dimension, segments[target.SegmentIndex], decision);
        }
    }

    private void Write(Dimension dimension, DimensionSegment? segment, DimensionTextLayoutDecision decision)
    {
        if (decision.IsPlaced
            && DimensionTextShiftHelper.TrySetTextPosition(dimension, segment, ToXyz(decision.Position, dimension), decision.RequiresLeader))
        {
            _placedTextOutlines.Add(decision.Outline);
            return;
        }

        _ = DimensionTextShiftHelper.TryResetTextPosition(dimension, segment);
        logger?.LogWarning(
            "dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}, parallel {ParallelAttempts}, perpendicular {PerpendicularAttempts}",
            dimension.Id,
            decision.SegmentIndex,
            decision.ParallelAttempts,
            decision.PerpendicularAttempts);
    }

    private static bool TryBuildLine(Dimension dimension, DimensionTextLayoutContext context, out DimensionTextLayoutLine line, out IReadOnlyList<DimensionSegment?> segments, out DimensionTextSearchArea searchArea)
    {
        var layoutSegments = new List<DimensionTextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        int index = 0;
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (!DimensionTextPositions.TryRead(dimension, segment, out XYZ position) || !segment.Value.HasValue)
            {
                continue;
            }

            layoutSegments.Add(new DimensionTextLayoutSegment(index, segment.Value.Value, TopologyXyz.ToTopologyPoint(position)));
            handles.Add(segment);
            index++;
        }

        if (layoutSegments.Count == 0)
        {
            // WHY: у цепочки Dimension.Value бросает тот же InvalidOperationException, что и IsLocked / TextPosition.
            if (anySegment
                || !dimension.Value.HasValue
                || !DimensionTextPositions.TryRead(dimension, segment: null, out XYZ position))
            {
                line = default;
                segments = [];
                searchArea = default;
                return false;
            }

            layoutSegments.Add(new DimensionTextLayoutSegment(0, dimension.Value.Value, TopologyXyz.ToTopologyPoint(position)));
            handles.Add(null);
        }

        line = new DimensionTextLayoutLine(
            TopologyXyz.ToTopologyPoint(context.Along),
            TopologyXyz.ToTopologyPoint(context.Perpendicular),
            context.Kind,
            layoutSegments);
        segments = handles;
        searchArea = SearchArea(dimension, layoutSegments);
        return true;
    }

    private static DimensionTextSearchArea SearchArea(Dimension dimension, IReadOnlyList<DimensionTextLayoutSegment> layoutSegments)
    {
        if (dimension.Curve is Line { IsBound: true } curve)
        {
            return DimensionTextSearchArea.FromLine(
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(0)),
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(1)),
                AlongMarginFt,
                PerpendicularMarginFt);
        }

        TopologyPoint first = layoutSegments[0].Center;
        TopologyPoint last = layoutSegments[^1].Center;
        return DimensionTextSearchArea.FromLine(first, last, AlongMarginFt, PerpendicularMarginFt);
    }

    private static XYZ ToXyz(TopologyPoint point, Dimension dimension)
    {
        double z = dimension.Curve is Line curve
            ? (curve.IsBound ? curve.GetEndPoint(0).Z : curve.Origin.Z)
            : 0;
        return TopologyXyz.ToXyz(point, z);
    }
}
