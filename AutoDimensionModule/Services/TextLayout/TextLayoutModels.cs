using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutSegment(double Length, XYZ Center);

internal readonly record struct TextLayoutLine(
    XYZ Along,
    XYZ Perpendicular,
    IReadOnlyList<TextLayoutSegment> Segments);

internal readonly record struct TextLayoutDecision(
    int SegmentIndex,
    bool IsPlaced,
    XYZ Position,
    TextOutline Outline,
    bool RequiresLeader);

internal sealed record TextLayoutInput(
    TextLayoutLine Line,
    TextOutlineSizing Sizing,
    IReadOnlyList<double> TextWidths,
    IReadOnlyList<PlanSectionOutline> Obstacles,
    IReadOnlyList<PlanarSegment> LeaderObstacles,
    double CutElevation);
