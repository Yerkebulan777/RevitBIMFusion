using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(DimensionTextWidthMeasurer textWidthMeasurer, PlanHostSnapshot hosts, List<TextOutline> _placedTextOutlines, ILogger? logger, DimensionTextLayoutOptions _textLayoutOptions)
{
    private static readonly double _alongMarginFt = UnitManager.MmToFoot(1500);
    private static readonly double _perpendicularMarginFt = UnitManager.MmToFoot(3000);
    private readonly List<PlanarSegment> _placedLeaders = [];

    internal List<TextOutline> PlacedOutlines { get; } = [];

    internal void Place(Dimension dimension, DimensionTextLayoutContext context, List<DimensionTextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();

        XYZ along = TopologyXyz.ToPlanar(context.Along);
        var line = new DimensionTextLayoutLine(along, TopologyXyz.ToPlanar(context.Perpendicular), context.Kind, layoutSegments);
        DimensionTextSearchArea searchArea = SearchArea(dimension, layoutSegments);

        IReadOnlyList<PlanElementOutline> nearbyElements = hosts.CollectObstacles(along, searchArea);

        int chainStartIndex = _placedTextOutlines.Count;
        IReadOnlyList<TextOutline> foreignTexts = searchArea.CollectForeignTextObstacles(_placedTextOutlines, chainStartIndex);

        var textBoxes = new List<PlanElementOutline>(foreignTexts.Count + line.Segments.Count);

        foreach (TextOutline text in foreignTexts)
        {
            textBoxes.Add(text.ToWorldBox());
        }

        var glyphMetrics = new DimensionTextGlyphMetrics[line.Segments.Count];
        var widths = new double[line.Segments.Count];
        for (int i = 0; i < line.Segments.Count; i++)
        {
            glyphMetrics[i] = GlyphMetrics(dimension, handles[i], sizing);
            widths[i] = glyphMetrics[i].Width;
        }

        var input = new DimensionTextLayoutExactInput(
            line,
            sizing,
            _textLayoutOptions,
            widths,
            nearbyElements,
            textBoxes,
            _placedLeaders);
        foreach (DimensionTextLayoutDecision decision in DimensionTextLayoutExactEngine.Plan(input))
        {
            if (Write(dimension, handles[decision.SegmentIndex], decision, glyphMetrics[decision.SegmentIndex]))
            {
                textBoxes.Add(decision.Outline.ToWorldBox());
                if (decision.RequiresLeader)
                {
                    _placedLeaders.Add(new PlanarSegment(
                        TopologyXyz.ToTopologyPoint(line.Segments[decision.SegmentIndex].Center),
                        TopologyXyz.ToTopologyPoint(decision.Position)));
                }
            }
        }
    }

    private DimensionTextGlyphMetrics GlyphMetrics(
        Dimension dimension,
        DimensionSegment? segment,
        TextOutlineSizing sizing) =>
        textWidthMeasurer.TryMeasureGlyphMetrics(dimension, segment, out DimensionTextGlyphMetrics metrics)
            ? metrics
            : new DimensionTextGlyphMetrics(sizing.Width, sizing.Height, sizing.Clearance, default);

    private bool Write(
        Dimension dimension,
        DimensionSegment? segment,
        DimensionTextLayoutDecision decision,
        DimensionTextGlyphMetrics glyphMetrics)
    {
        if (!decision.IsPlaced
            || !DimensionTextShiftHelper.TrySetTextPosition(
                dimension, segment, WithCurveZ(decision.Position, dimension), decision.RequiresLeader))
        {
            _ = DimensionTextShiftHelper.TryResetTextPosition(dimension, segment);
            logger?.LogWarning(
                "dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}, parallel {ParallelAttempts}, perpendicular {PerpendicularAttempts}",
                dimension.Id,
                decision.SegmentIndex,
                decision.ParallelAttempts,
                decision.PerpendicularAttempts);
            return false;
        }

        _placedTextOutlines.Add(decision.Outline);
        if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
        {
            PlacedOutlines.Add(glyphMetrics.CreateOutline(
                decision.Outline,
                TopologyXyz.ToPlanar(position),
                DimensionTextPositions.IsPointOnCurve(dimension.Curve, position)));
        }
        else
        {
            logger?.LogWarning(
                "dimensions text outline skip: dimension {DimensionId}, confirmed text position unavailable",
                dimension.Id);
        }

        return true;
    }

    private static DimensionTextSearchArea SearchArea(Dimension dimension, IReadOnlyList<DimensionTextLayoutSegment> layoutSegments)
    {
        if (dimension.Curve is Line { IsBound: true } curve)
        {
            return DimensionTextSearchArea.FromLine(
                TopologyXyz.ToPlanar(curve.GetEndPoint(0)),
                TopologyXyz.ToPlanar(curve.GetEndPoint(1)),
                _alongMarginFt,
                _perpendicularMarginFt);
        }

        XYZ first = layoutSegments[0].Center;
        XYZ last = layoutSegments[^1].Center;
        return DimensionTextSearchArea.FromLine(first, last, _alongMarginFt, _perpendicularMarginFt);
    }

    private static XYZ WithCurveZ(XYZ point, Dimension dimension)
    {
        double z = dimension.Curve is Line curve
            ? (curve.IsBound ? curve.GetEndPoint(0).Z : curve.Origin.Z)
            : 0;
        return new XYZ(point.X, point.Y, z);
    }
}
