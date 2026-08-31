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

        XYZ along = new(context.Along.X, context.Along.Y, 0);

        var line = new DimensionTextLayoutLine(along, new XYZ(context.Perpendicular.X, context.Perpendicular.Y, 0), context.Kind, layoutSegments);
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
                        line.Segments[decision.SegmentIndex].Center,
                        decision.Position));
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
                dimension, segment, new XYZ(decision.Position.X, decision.Position.Y, hosts.CutElevation), decision.RequiresLeader))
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
                new XYZ(position.X, position.Y, hosts.CutElevation),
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

    private DimensionTextSearchArea SearchArea(Dimension dimension, IReadOnlyList<DimensionTextLayoutSegment> layoutSegments)
    {
        double cutZ = hosts.CutElevation;
        if (dimension.Curve is Line { IsBound: true } curve)
        {
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            return DimensionTextSearchArea.FromLine(
                new XYZ(start.X, start.Y, cutZ),
                new XYZ(end.X, end.Y, cutZ),
                _alongMarginFt,
                _perpendicularMarginFt);
        }

        XYZ first = layoutSegments[0].Center;
        XYZ last = layoutSegments[^1].Center;
        return DimensionTextSearchArea.FromLine(first, last, _alongMarginFt, _perpendicularMarginFt);
    }
}
