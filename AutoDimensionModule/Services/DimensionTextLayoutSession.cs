using Autodesk.Revit.DB;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(DimensionTextWidthMeasurer textWidthMeasurer, PlanHostSnapshot hosts, List<TextOutline> placedTextOutlines, ILogger? logger)
{
    private static readonly double _alongMarginFt = UnitManager.MmToFoot(1500);
    private static readonly double _perpendicularMarginFt = UnitManager.MmToFoot(3000);
    private readonly List<PlanarSegment> _placedLeaders = [];
    internal List<TextOutline> PlacedOutlines { get; } = [];

    internal void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        XYZ along = new(context.Along.X, context.Along.Y, 0);

        XYZ perpendicular = new(context.Perpendicular.X, context.Perpendicular.Y, 0);

        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();

        var line = new TextLayoutLine(along, perpendicular, layoutSegments);

        DimensionTextSearchArea searchArea = SearchArea(dimension, layoutSegments);

        IReadOnlyList<PlanElementOutline> nearbyElements = hosts.CollectObstacles(along, searchArea);

        IReadOnlyList<TextOutline> foreignTexts = searchArea.CollectForeignTextObstacles(placedTextOutlines);

        var obstacles = new List<PlanElementOutline>(nearbyElements.Count + foreignTexts.Count);

        obstacles.AddRange(nearbyElements);

        foreach (TextOutline text in foreignTexts)
        {
            obstacles.Add(text.ToWorldBox());
        }

        var glyphMetrics = new DimensionTextGlyphMetrics[line.Segments.Count];
        double[] widths = new double[line.Segments.Count];

        for (int idx = 0; idx < line.Segments.Count; idx++)
        {
            if (!textWidthMeasurer.TryMeasureGlyphMetrics(dimension, handles[idx], out DimensionTextGlyphMetrics metrics))
            {
                glyphMetrics[idx] = new DimensionTextGlyphMetrics(sizing.Width, sizing.Height, sizing.Clearance, default);
            }
            else
            {
                glyphMetrics[idx] = metrics;
            }

            widths[idx] = glyphMetrics[idx].Width;
        }

        var input = new TextLayoutInput(line, sizing, widths, obstacles, _placedLeaders);

        foreach (TextLayoutDecision decision in TextLayoutEngine.Run(input))
        {
            if (Write(dimension, handles[decision.SegmentIndex], decision, glyphMetrics[decision.SegmentIndex]) && decision.RequiresLeader)
            {
                _placedLeaders.Add(new PlanarSegment(line.Segments[decision.SegmentIndex].Center, decision.Position));
            }
        }
    }

    private bool Write(Dimension dimension, DimensionSegment? segment, TextLayoutDecision decision, DimensionTextGlyphMetrics glyphMetrics)
    {
        XYZ textPosition = new(decision.Position.X, decision.Position.Y, hosts.CutElevation);
        if (!decision.IsPlaced || !DimensionTextShiftHelper.TrySetTextPosition(dimension, segment, textPosition, decision.RequiresLeader))
        {
            _ = DimensionTextShiftHelper.TryResetTextPosition(dimension, segment);
            logger?.LogWarning(
                "dimensions text no-space: dimension {DimensionId}, segment {SegmentIndex}",
                dimension.Id,
                decision.SegmentIndex);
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

    private DimensionTextSearchArea SearchArea(Dimension dimension, IReadOnlyList<TextLayoutSegment> layoutSegments)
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
