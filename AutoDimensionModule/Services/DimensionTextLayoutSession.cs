using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(DimensionTextWidthMeasurer textWidthMeasurer, PlanHostSnapshot hosts, List<TextOutline> placedTextOutlines)
{
    internal const string PlacedOutlineName = "11 DIM Place";
    private static readonly Color _placedOutlineColor = new(0, 200, 0);
    private readonly List<PlanarSegment> _placedLeaders = [];
    private readonly List<TextOutline> _placedOutlines = [];

    internal void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        XYZ along = new(context.Along.X, context.Along.Y, 0);

        XYZ perpendicular = new(context.Perpendicular.X, context.Perpendicular.Y, 0);

        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();

        var line = new TextLayoutLine(along, perpendicular, layoutSegments);

        List<Outline> obstacles = hosts.CollectObstacles(along);
        obstacles.AddRange(placedTextOutlines.ConvertAll(text => text.ToOutline(hosts.CutElevation)));

        var glyphMetrics = new DimensionTextGlyphMetrics[line.Segments.Count];

        double[] widths = new double[line.Segments.Count];

        for (int idx = 0; idx < line.Segments.Count; idx++)
        {
            DimensionTextGlyphMetrics metrics = textWidthMeasurer.MeasureGlyphMetrics(dimension, handles[idx]);
            glyphMetrics[idx] = metrics;
            widths[idx] = metrics.Width;
        }

        var input = new TextLayoutInput(line, sizing, widths, obstacles, _placedLeaders, hosts.CutElevation);

        var engine = new TextLayoutEngine(input);
        foreach (TextLayoutDecision decision in engine.Run())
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
            return false;
        }

        placedTextOutlines.Add(decision.Outline);

        // Подтвердите положение текста, считав его обратно из размерного элемента
        if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
        {
            XYZ confirmedPosition = new(position.X, position.Y, hosts.CutElevation);
            TextOutline placed = glyphMetrics.CreateOutline(decision.Outline, confirmedPosition);
            _placedOutlines.Add(placed);
        }

        return true;
    }

    internal void DrawPlacedOutlines(ViewPlan view)
    {
        Document doc = view.Document;
        double minLength = doc.Application.ShortCurveTolerance;
        double cutZ = PlanDimensionSettings.CutZ;

        Element style = doc.GetElement(PlanDebugLineHelper.EnsureLineStyle(doc, PlacedOutlineName, _placedOutlineColor));

        OverrideGraphicSettings overrides = new OverrideGraphicSettings().SetProjectionLineColor(_placedOutlineColor).SetProjectionLineWeight(PlanDebugLineHelper.ThinWeight);

        foreach (TextOutline outline in _placedOutlines)
        {
            var box = outline.ToOutline(cutZ);
            XYZ[] corners = PlanOutline.Corners(box, cutZ);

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
}
