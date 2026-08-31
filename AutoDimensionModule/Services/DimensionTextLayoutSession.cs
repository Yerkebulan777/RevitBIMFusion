using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(DimensionTextWidthMeasurer textWidthMeasurer, PlanHostSnapshot hosts, List<TextOutline> placedTextOutlines, ILogger? logger)
{
    internal const string PlacedOutlineName = "11 DIM Place";

    private static readonly Color _placedOutlineColor = new(0, 200, 0);
    private static readonly double _alongMarginFt = UnitManager.MmToFoot(1500);
    private static readonly double _perpendicularMarginFt = UnitManager.MmToFoot(3000);
    private readonly List<PlanarSegment> _placedLeaders = [];
    private readonly List<TextOutline> _placedOutlines = [];

    internal void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        XYZ along = new(context.Along.X, context.Along.Y, 0);

        XYZ perpendicular = new(context.Perpendicular.X, context.Perpendicular.Y, 0);

        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();

        var line = new TextLayoutLine(along, perpendicular, layoutSegments);

        PlanSectionOutline searchArea = SearchArea(dimension, layoutSegments);
        IReadOnlyList<PlanSectionOutline> nearbyElements = hosts.CollectObstacles(along, searchArea);
        var obstacles = new List<PlanSectionOutline>(nearbyElements.Count + placedTextOutlines.Count);

        obstacles.AddRange(nearbyElements);

        foreach (TextOutline text in placedTextOutlines)
        {
            PlanSectionOutline box = text.ToSection(hosts.CutElevation);

            if (searchArea.Intersects(box))
            {
                obstacles.Add(box);
            }
        }

        var glyphMetrics = new DimensionTextGlyphMetrics[line.Segments.Count];

        double[] widths = new double[line.Segments.Count];

        for (int idx = 0; idx < line.Segments.Count; idx++)
        {
            if (!textWidthMeasurer.TryMeasureGlyphMetrics(dimension, handles[idx], out DimensionTextGlyphMetrics metrics))
            {
                // Если не удалось измерить метрики, используем размеры по умолчанию из sizing
                glyphMetrics[idx] = new DimensionTextGlyphMetrics(sizing.Width, sizing.Height, sizing.Clearance, default);
            }
            else
            {
                glyphMetrics[idx] = metrics;
            }

            widths[idx] = glyphMetrics[idx].Width;
        }

        var input = new TextLayoutInput(line, sizing, widths, obstacles, _placedLeaders, hosts.CutElevation);

        // Запустите движок макета, чтобы определить расположение каждого сегмента текста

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

        // Подтвердите положение текста, считав его обратно из размерного элемента
        if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
        {
            XYZ confirmedPosition = new(position.X, position.Y, hosts.CutElevation);
            bool onCurve = DimensionTextPositions.IsPointOnCurve(dimension.Curve, position);
            TextOutline placed = glyphMetrics.CreateOutline(decision.Outline, confirmedPosition, onCurve);
            _placedOutlines.Add(placed);
        }
        else
        {
            logger?.LogWarning("dimensions text outline skip: dimension {DimensionId}, confirmed text position unavailable", dimension.Id);
        }

        return true;
    }

    internal void DrawPlacedOutlines(ViewPlan view, double cutZ)
    {
        Document doc = view.Document;
        double minLength = doc.Application.ShortCurveTolerance;

        Element style = doc.GetElement(PlanDebugLineHelper.EnsureLineStyle(doc, PlacedOutlineName, _placedOutlineColor));

        OverrideGraphicSettings overrides = new OverrideGraphicSettings().SetProjectionLineColor(_placedOutlineColor).SetProjectionLineWeight(PlanDebugLineHelper.ThinWeight);

        foreach (TextOutline outline in _placedOutlines)
        {
            XYZ[] corners = outline.ToSection(cutZ).Corners(cutZ);
            for (int i = 0; i < corners.Length; i++)
            {
                XYZ start = corners[i];
                XYZ end = corners[(i + 1) % corners.Length];
                if (start.DistanceTo(end) < minLength)
                {
                    continue;
                }

                PlanDebugLineHelper.TryDraw(doc, view, Line.CreateBound(start, end), overrides, style);
            }
        }
    }

    private PlanSectionOutline SearchArea(Dimension dimension, IReadOnlyList<TextLayoutSegment> layoutSegments)
    {
        double cutZ = hosts.CutElevation;
        if (dimension.Curve is Line { IsBound: true } curve)
        {
            XYZ startPoint = curve.GetEndPoint(0);
            XYZ endPoint = curve.GetEndPoint(1);
            return PlanSectionOutline.FromLine(
                new XYZ(startPoint.X, startPoint.Y, cutZ),
                new XYZ(endPoint.X, endPoint.Y, cutZ),
                _alongMarginFt,
                _perpendicularMarginFt,
                cutZ);
        }

        XYZ first = layoutSegments[0].Center;
        XYZ last = layoutSegments[^1].Center;
        return PlanSectionOutline.FromLine(first, last, _alongMarginFt, _perpendicularMarginFt, cutZ);
    }
}
