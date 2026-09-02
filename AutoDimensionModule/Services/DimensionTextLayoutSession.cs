using Autodesk.Revit.DB;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession(DimensionTextWidthMeasurer textWidthMeasurer, PlanHostSnapshot hosts, List<TextOutline> placedTextOutlines)
{
    internal const string PlacedOutlineName = "11 DIM Place";
    private static readonly Color _placedOutlineColor = new(0, 200, 0);
    private readonly List<PlanarSegment> _placedLeaders = [];
    private readonly List<Outline> _placedOutlines = [];

    internal void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        if (layoutSegments.Count == 0)
        {
            return;
        }

        XYZ along = new(context.Along.X, context.Along.Y, 0);

        XYZ perpendicular = new(context.Perpendicular.X, context.Perpendicular.Y, 0);

        TextGlyphMetrics glyphMetrics = textWidthMeasurer.ResolveGlyphMetrics(dimension);

        var line = new TextLayoutLine(along, perpendicular, layoutSegments);

        List<Outline> obstacles = hosts.CollectObstacles(along);
        List<Outline> placedOutlines = placedTextOutlines.ConvertAll(text => text.ToOutline(hosts.CutElevation));
        obstacles.AddRange(placedOutlines);

        var input = new TextLayoutInput(line, glyphMetrics, obstacles, _placedLeaders, hosts.CutElevation);

        var engine = new TextLayoutEngine(input);

        foreach (TextLayoutDecision decision in engine.Run())
        {
            ApplyDecision(dimension, line, handles, glyphMetrics, decision);
        }
    }

    /// <summary>
    /// Применяет решение о макете к измерению, обновляя положение текста.
    /// </summary>
    private void ApplyDecision(
        Dimension dimension,
        TextLayoutLine line,
        List<DimensionSegment?> handles,
        TextGlyphMetrics glyphMetrics,
        TextLayoutDecision decision)
    {
        if (decision.Outcome == TextLayoutOutcome.LeaveDefault)
        {
            RegisterPlacedOutline(decision.Outline);
            return;
        }

        if (Write(dimension, handles[decision.SegmentIndex], decision, glyphMetrics) && decision.RequiresLeader)
        {
            XYZ segmentCenter = line.Segments[decision.SegmentIndex].Center;
            _placedLeaders.Add(new PlanarSegment(segmentCenter, decision.Position));
        }
    }

    private bool Write(Dimension dimension, DimensionSegment? segment, TextLayoutDecision decision, TextGlyphMetrics glyphMetrics)
    {
        XYZ textPosition = new(decision.Position.X, decision.Position.Y, hosts.CutElevation);

        if (decision.Outcome != TextLayoutOutcome.Placed || !TextShiftHelper.TrySetTextPosition(dimension, segment, textPosition, decision.RequiresLeader))
        {
            return !TextShiftHelper.TryResetTextPosition(dimension, segment);
        }

        if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
        {
            XYZ confirmedPosition = new(position.X, position.Y, hosts.CutElevation);
            TextOutline placed = glyphMetrics.CreateProxyOutline(confirmedPosition, decision.Outline.Along);
            RegisterPlacedOutline(placed);
        }
        else
        {
            RegisterPlacedOutline(decision.Outline);
        }

        return true;
    }

    private void RegisterPlacedOutline(TextOutline outline)
    {
        placedTextOutlines.Add(outline);
        _placedOutlines.Add(outline.ToOutline(hosts.CutElevation));
    }

    internal void DrawPlacedOutlines(ViewPlan view)
    {
        Document doc = view.Document;
        double cutZ = hosts.CutElevation;
        double minLength = doc.Application.ShortCurveTolerance;

        DebugLineHelper.PlanDebugLineAppearance appearance = DebugLineHelper.CreateAppearance(doc, PlacedOutlineName, _placedOutlineColor);

        foreach (Outline outline in _placedOutlines)
        {
            XYZ[] corners = PlanOutline.Corners(outline, cutZ);

            for (int idx = 0; idx < corners.Length; idx++)
            {
                XYZ start = corners[idx];
                XYZ end = corners[(idx + 1) % corners.Length];
                if (start.DistanceTo(end) < minLength)
                {
                    continue;
                }

                var edge = Line.CreateBound(start, end);
                DebugLineHelper.TryDraw(doc, view, edge, appearance);
            }
        }
    }
}
