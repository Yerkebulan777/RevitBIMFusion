using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(View view, TextOutlineSizing sizing, PlanHostSnapshot hosts, ILogger? logger)
{
    private static readonly double AlongMarginFt = UnitManager.MmToFoot(1500);
    private static readonly double PerpendicularMarginFt = UnitManager.MmToFoot(3000);

    private readonly List<TextOutline> _placedTextOutlines = CollectExistingOutlines(view, sizing);

    internal void Place(Dimension dimension, DimensionTextLayoutContext context)
    {
        if (!TryBuildLine(dimension, context, out DimensionTextLayoutLine line, out IReadOnlyList<DimensionSegment?> segments, out DimensionTextSearchArea searchArea))
        {
            return;
        }

        TopologyPoint along = TopologyXyz.ToTopologyPoint(context.Along);
        IReadOnlyList<PlanElementOutline> nearbyElements = hosts.CollectObstacles(along, searchArea);
        int chainStartIndex = _placedTextOutlines.Count;

        foreach (DimensionTextLayoutTarget target in DimensionTextLayoutPlanner.CreateTargets(line, sizing))
        {
            IReadOnlyList<TextOutline> nearbyTexts = searchArea.SelectTextObstacles(_placedTextOutlines, chainStartIndex);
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

    private static List<TextOutline> CollectExistingOutlines(View hostView, TextOutlineSizing outlineSizing, ILogger? hostLogger)
    {
        var outlines = new List<TextOutline>();
        foreach (Dimension dimension in new FilteredElementCollector(hostView.Document, hostView.Id)
                     .OfClass(typeof(Dimension))
                     .Cast<Dimension>())
        {
            TopologyPoint along = dimension.Curve is Line curve
                ? TopologyXyz.ToTopologyPoint(curve.Direction)
                : new TopologyPoint(1, 0);
            foreach (XYZ position in ReadTextPositions(dimension, hostLogger))
            {
                outlines.Add(new TextOutline(TopologyXyz.ToTopologyPoint(position), along, outlineSizing.Width, outlineSizing.Height));
            }
        }

        return outlines;
    }

    private static IEnumerable<XYZ> ReadTextPositions(Dimension dimension, ILogger? hostLogger)
    {
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (TryReadTextPosition(dimension, segment, hostLogger, out XYZ position))
            {
                yield return position;
            }
        }

        if (!anySegment && TryReadTextPosition(dimension, segment: null, hostLogger, out XYZ whole))
        {
            yield return whole;
        }
    }

    private static bool TryBuildLine(Dimension dimension, DimensionTextLayoutContext context, out DimensionTextLayoutLine line, out IReadOnlyList<DimensionSegment?> segments, out DimensionTextSearchArea searchArea)
    {
        var layoutSegments = new List<DimensionTextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        int index = 0;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            if (!TryReadTextPosition(dimension, segment, hostLogger: null, out XYZ position) || !segment.Value.HasValue)
            {
                continue;
            }

            layoutSegments.Add(new DimensionTextLayoutSegment(index, segment.Value.Value, TopologyXyz.ToTopologyPoint(position)));
            handles.Add(segment);
            index++;
        }

        if (layoutSegments.Count == 0)
        {
            if (!dimension.Value.HasValue || !TryReadTextPosition(dimension, segment: null, hostLogger: null, out XYZ position))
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

    private static bool TryReadTextPosition(Dimension dimension, DimensionSegment? segment, ILogger? hostLogger, out XYZ position)
    {
        try
        {
            position = segment is not null ? segment.TextPosition : dimension.TextPosition;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            hostLogger?.LogDebug("dimensions text skip: dimension {DimensionId}", dimension.Id);
            position = XYZ.Zero;
            return false;
        }
    }

    private static XYZ ToXyz(TopologyPoint point, Dimension dimension)
    {
        double z = dimension.Curve is Line curve
            ? (curve.IsBound ? curve.GetEndPoint(0).Z : curve.Origin.Z)
            : 0;
        return TopologyXyz.ToXyz(point, z);
    }
}
