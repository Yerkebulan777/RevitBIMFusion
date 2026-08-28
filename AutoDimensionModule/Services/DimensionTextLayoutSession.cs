using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(
    DimensionTextWidthMeasurer textWidthMeasurer,
    PlanHostSnapshot hosts,
    List<TextOutline> _placedTextOutlines,
    ILogger? logger,
    DimensionTextLayoutOptions _textLayoutOptions)
{
    private static readonly double AlongMarginFt = UnitManager.MmToFoot(1500);
    private static readonly double PerpendicularMarginFt = UnitManager.MmToFoot(3000);

    // Плановые контуры остаются препятствиями для следующих цепочек. Здесь храним
    // только подтверждённые Revit позиции для зелёного debug-контура.
    internal List<TextOutline> PlacedOutlines { get; } = [];

    internal void Place(
        Dimension dimension,
        DimensionTextLayoutContext context,
        List<DimensionTextLayoutSegment> layoutSegments,
        List<DimensionSegment?> handles)
    {
        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();
        var line = new DimensionTextLayoutLine(
            TopologyXyz.ToTopologyPoint(context.Along),
            TopologyXyz.ToTopologyPoint(context.Perpendicular),
            context.Kind,
            layoutSegments);
        DimensionTextSearchArea searchArea = SearchArea(dimension, layoutSegments);
        TopologyPoint along = TopologyXyz.ToTopologyPoint(context.Along);
        IReadOnlyList<PlanElementOutline> nearbyElements = hosts.CollectObstacles(along, searchArea);
        int chainStartIndex = _placedTextOutlines.Count;
        IReadOnlyList<TextOutline> foreignTexts = searchArea.CollectForeignTextObstacles(_placedTextOutlines, chainStartIndex);
        var textBoxes = new List<PlanElementOutline>(foreignTexts.Count + line.Segments.Count);
        foreach (TextOutline text in foreignTexts)
        {
            textBoxes.Add(text.ToWorldBox());
        }

        if (_textLayoutOptions.Engine == DimensionTextLayoutEngine.Exact)
        {
            PlaceExact(dimension, line, sizing, nearbyElements, textBoxes, handles);
        }
        else
        {
            PlaceFirstFit(dimension, line, sizing, nearbyElements, textBoxes, handles);
        }
    }

    private void PlaceExact(
        Dimension dimension,
        DimensionTextLayoutLine line,
        TextOutlineSizing sizing,
        IReadOnlyList<PlanElementOutline> nearbyElements,
        List<PlanElementOutline> textBoxes,
        List<DimensionSegment?> handles)
    {
        // w_i — ширина по замерам глифа (кэш DimensionTextWidthMeasurer), fallback — эталон.
        var widths = new double[line.Segments.Count];
        for (int i = 0; i < line.Segments.Count; i++)
        {
            widths[i] = textWidthMeasurer.TryMeasureTextWidth(dimension, handles[i], out double width)
                ? width
                : sizing.Width;
        }

        var input = new DimensionTextLayoutExactInput(
            line,
            sizing,
            _textLayoutOptions,
            widths,
            nearbyElements,
            textBoxes);
        IReadOnlyList<DimensionTextLayoutDecision> decisions = DimensionTextLayoutExactEngine.Plan(input);
        var placed = new List<PlacedTextOutline>();
        foreach (DimensionTextLayoutDecision decision in decisions)
        {
            if (Write(dimension, handles[decision.SegmentIndex], decision))
            {
                placed.Add(new PlacedTextOutline(decision.SegmentIndex, handles[decision.SegmentIndex], decision.Outline));
                textBoxes.Add(decision.Outline.ToWorldBox());
            }
        }

        RefreshPlacedOutlines(dimension, placed);
    }

    private void PlaceFirstFit(
        Dimension dimension,
        DimensionTextLayoutLine line,
        TextOutlineSizing sizing,
        IReadOnlyList<PlanElementOutline> nearbyElements,
        List<PlanElementOutline> textBoxes,
        List<DimensionSegment?> handles)
    {
        double alongStep = DimensionTextLayoutPlanner.AlongShiftModule(sizing.Width, line.Segments);
        var placed = new List<PlacedTextOutline>();
        foreach (DimensionTextLayoutTarget target in DimensionTextLayoutPlanner.CreateTargets(line, sizing))
        {
            DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlaceAt(
                line, target, sizing, nearbyElements, textBoxes, alongStep);
            if (Write(dimension, handles[target.SegmentIndex], decision))
            {
                placed.Add(new PlacedTextOutline(target.SegmentIndex, handles[target.SegmentIndex], decision.Outline));
                textBoxes.Add(decision.Outline.ToWorldBox());
            }
        }

        RefreshPlacedOutlines(dimension, placed);
    }

    private bool Write(Dimension dimension, DimensionSegment? segment, DimensionTextLayoutDecision decision)
    {
        if (decision.IsPlaced
            && DimensionTextShiftHelper.TrySetTextPosition(dimension, segment, ToXyz(decision.Position, dimension), decision.RequiresLeader))
        {
            _placedTextOutlines.Add(decision.Outline);
            return true;
        }

        _ = DimensionTextShiftHelper.TryResetTextPosition(dimension, segment);
        logger?.LogWarning(
            "dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}, parallel {ParallelAttempts}, perpendicular {PerpendicularAttempts}",
            dimension.Id,
            decision.SegmentIndex,
            decision.ParallelAttempts,
            decision.PerpendicularAttempts);
        return false;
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

    private void RefreshPlacedOutlines(Dimension dimension, IReadOnlyList<PlacedTextOutline> placed)
    {
        if (placed.Count == 0)
        {
            return;
        }

        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();
        var metricsUnavailableSegments = new List<int>();
        foreach (PlacedTextOutline outline in placed)
        {
            if (DimensionTextPositions.TryRead(dimension, outline.Segment, out XYZ position))
            {
                bool onCurve = DimensionTextPositions.IsPointOnCurve(dimension.Curve, position);
                if (textWidthMeasurer.TryMeasureGlyphMetrics(dimension, outline.Segment, out DimensionTextGlyphMetrics metrics))
                {
                    PlacedOutlines.Add(metrics.CreateOutline(
                        outline.Outline,
                        TopologyXyz.ToTopologyPoint(position),
                        onCurve));
                }
                else
                {
                    metricsUnavailableSegments.Add(outline.SegmentIndex);
                    TopologyPoint point = TopologyXyz.ToTopologyPoint(position);
                    TopologyPoint up = outline.Outline.Perpendicular;
                    TopologyPoint center = onCurve
                        ? point + (up * ((sizing.Height / 2) + sizing.Clearance))
                        : point;
                    PlacedOutlines.Add(new TextOutline(center, outline.Outline.Along, sizing.Width, sizing.Height));
                }
            }
            else
            {
                logger?.LogWarning(
                    "dimensions text outline skip: dimension {DimensionId}, segment {SegmentIndex}, confirmed text position unavailable",
                    dimension.Id,
                    outline.SegmentIndex);
            }
        }

        if (metricsUnavailableSegments.Count > 0)
        {
            logger?.LogWarning(
                "dimensions text outline fallback: dimension {DimensionId}, segments {SegmentIndices}, glyph metrics unavailable",
                dimension.Id,
                metricsUnavailableSegments);
        }
    }

    private readonly record struct PlacedTextOutline(int SegmentIndex, DimensionSegment? Segment, TextOutline Outline);
}
