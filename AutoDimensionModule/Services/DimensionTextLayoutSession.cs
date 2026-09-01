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
    private readonly List<TextOutline> _placedOutlines = [];

    internal void Place(Dimension dimension, TextLayoutChainAxes context, List<TextLayoutSegment> layoutSegments, List<DimensionSegment?> handles)
    {
        XYZ along = new(context.Along.X, context.Along.Y, 0);

        XYZ perpendicular = new(context.Perpendicular.X, context.Perpendicular.Y, 0);

        TextOutlineSizing sizing = textWidthMeasurer.MeasureReferenceOutline();
        DimensionTextGlyphMetrics glyphMetrics = textWidthMeasurer.ResolveGlyphMetrics(dimension);

        var line = new TextLayoutLine(along, perpendicular, layoutSegments);

        List<Outline> obstacles = hosts.CollectObstacles(along);
        List<Outline> placedOutlines = placedTextOutlines.ConvertAll(text => text.ToOutline(hosts.CutElevation));
        obstacles.AddRange(placedOutlines);

        var input = new TextLayoutInput(line, sizing, obstacles, _placedLeaders, hosts.CutElevation);

        var engine = new TextLayoutEngine(input);

        foreach (TextLayoutDecision decision in engine.Run())
        {
            if (Write(dimension, handles[decision.SegmentIndex], decision, glyphMetrics) && decision.RequiresLeader)
            {
                XYZ segmentCenter = line.Segments[decision.SegmentIndex].Center;
                _placedLeaders.Add(new PlanarSegment(segmentCenter, decision.Position));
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

        if (DimensionTextPositions.TryRead(dimension, segment, out XYZ position))
        {
            XYZ confirmedPosition = new(position.X, position.Y, hosts.CutElevation);
            TextOutline outline = decision.Outline;
            XYZ centerShift = confirmedPosition - textPosition;
            XYZ confirmedCenter = outline.Center + centerShift;
            _placedOutlines.Add(new TextOutline(
                confirmedCenter,
                outline.Along,
                glyphMetrics.Width,
                glyphMetrics.Height));
        }

        return true;
    }

    internal void DrawPlacedOutlines(ViewPlan view)
    {
        Document doc = view.Document;
        double cutZ = hosts.CutElevation;
        double minLength = doc.Application.ShortCurveTolerance;

        DebugLineHelper.PlanDebugLineAppearance appearance = DebugLineHelper.CreateAppearance(doc, PlacedOutlineName, _placedOutlineColor);

        foreach (TextOutline outline in _placedOutlines)
        {
            var box = outline.ToOutline(cutZ);

            XYZ[] corners = PlanOutline.Corners(box, cutZ);

            for (int idx = 0; idx < corners.Length; idx++)
            {
                XYZ start = corners[idx];
                XYZ end = corners[(idx + 1) % corners.Length];
                if (start.DistanceTo(end) < minLength)
                {
                    continue;
                }

                Line edge = Line.CreateBound(start, end);
                DebugLineHelper.TryDraw(doc, view, edge, appearance);
            }
        }
    }
}
