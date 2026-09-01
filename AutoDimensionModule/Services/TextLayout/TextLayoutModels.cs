using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct TextLayoutSegment(double Length, XYZ Center);

internal readonly record struct TextLayoutLine(XYZ Along, XYZ Perpendicular, IReadOnlyList<TextLayoutSegment> Segments);

internal enum TextLayoutOutcome
{
    Missed = 0,
    LeaveDefault = 1,
    Placed = 2,
}

internal readonly record struct TextLayoutDecision(
    int SegmentIndex,
    TextLayoutOutcome Outcome,
    XYZ Position,
    TextOutline Outline,
    bool RequiresLeader);

internal sealed record TextLayoutInput(
    TextLayoutLine Line,
    DimensionTextGlyphMetrics GlyphMetrics,
    IReadOnlyList<Outline> Obstacles,
    IReadOnlyList<PlanarSegment> LeaderObstacles,
    double CutElevation);
