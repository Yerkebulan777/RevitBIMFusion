using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(DimensionTextWidthMeasurer textWidthMeasurer, PlanHostSnapshot hosts, List<TextOutline> placedTextOutlines, ILogger? logger, TextLayoutOptions _textLayoutOptions)
{
    private static readonly double _alongMarginFt = UnitManager.MmToFoot(1500);
    private static readonly double _perpendicularMarginFt = UnitManager.MmToFoot(3000);
    private readonly List<PlanarSegment> _placedLeaders = [];
    internal List<TextOutline> PlacedOutlines { get; } = [];


    internal void Place(Dimension dimension, DimensionTextLayoutContext context, List<DimensionTextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        XYZ along = new(context.Along.X, context.Along.Y, 0);
        XYZ perpendicular = new(context.Perpendicular.X, context.Perpendicular.Y, 0);

        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();

        var line = new DimensionTextLayoutLine(along, perpendicular, context.Kind, layoutSegments);

        DimensionTextSearchArea searchArea = SearchArea(dimension, layoutSegments);

        IReadOnlyList<PlanElementOutline> nearbyElements = hosts.CollectObstacles(along, searchArea);

        int chainStartIndex = placedTextOutlines.Count;

        IReadOnlyList<TextOutline> foreignTexts = searchArea.CollectForeignTextObstacles(placedTextOutlines, chainStartIndex);

        var textBoxes = new List<PlanElementOutline>(foreignTexts.Count + line.Segments.Count);

        foreach (TextOutline text in foreignTexts)
        {
            textBoxes.Add(text.ToWorldBox());
        }

        var glyphMetrics = new DimensionTextGlyphMetrics[line.Segments.Count];
        double[] widths = new double[line.Segments.Count];
        for (int i = 0; i < line.Segments.Count; i++)
        {
            glyphMetrics[i] = GlyphMetrics(dimension, handles[i], sizing);
            widths[i] = glyphMetrics[i].Width;
        }

        var input = new DimensionTextLayoutExactInput(line, sizing, _textLayoutOptions, widths, nearbyElements, textBoxes, _placedLeaders);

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

    private DimensionTextGlyphMetrics GlyphMetrics(Dimension dimension, DimensionSegment? segment, TextOutlineSizing sizing)
    {
        return textWidthMeasurer.TryMeasureGlyphMetrics(dimension, segment, out DimensionTextGlyphMetrics metrics)
            ? metrics
            : new DimensionTextGlyphMetrics(sizing.Width, sizing.Height, sizing.Clearance, default);
    }

    private bool Write(Dimension dimension, DimensionSegment? segment, DimensionTextLayoutDecision decision, DimensionTextGlyphMetrics glyphMetrics)
    {
        XYZ textPosition = new(decision.Position.X, decision.Position.Y, hosts.CutElevation);
        if (!decision.IsPlaced
            || !DimensionTextShiftHelper.TrySetTextPosition(dimension, segment, textPosition, decision.RequiresLeader))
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

        placedTextOutlines.Add(decision.Outline);
        if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
        {
            XYZ confirmedPosition = new(position.X, position.Y, hosts.CutElevation);
            bool onCurve = DimensionTextPositions.IsPointOnCurve(dimension.Curve, position);
            TextOutline placed = glyphMetrics.CreateOutline(decision.Outline, confirmedPosition, onCurve);
            PlacedOutlines.Add(placed);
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
            XYZ startPoint = curve.GetEndPoint(0);
            XYZ endPoint = curve.GetEndPoint(1);
            XYZ start = new(startPoint.X, startPoint.Y, cutZ);
            XYZ end = new(endPoint.X, endPoint.Y, cutZ);

            return DimensionTextSearchArea.FromLine(start, end, _alongMarginFt, _perpendicularMarginFt);
        }

        XYZ first = layoutSegments[0].Center;
        XYZ last = layoutSegments[^1].Center;

        return DimensionTextSearchArea.FromLine(first, last, _alongMarginFt, _perpendicularMarginFt);
    }
}
