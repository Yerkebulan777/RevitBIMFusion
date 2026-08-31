using AutoDimensionModule.Core;
using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum TextLayoutChainKind
{
    Perimeter,
    Room,
}

internal readonly record struct TextLayoutSegment(int Index, double Length, XYZ Center);

internal readonly record struct TextLayoutLine(
    XYZ Along,
    XYZ Perpendicular,
    TextLayoutChainKind Kind,
    IReadOnlyList<TextLayoutSegment> Segments);

internal readonly record struct TextLayoutDecision(
    int SegmentIndex,
    bool IsPlaced,
    XYZ Position,
    TextOutline Outline,
    bool RequiresLeader,
    int ParallelAttempts,
    int PerpendicularAttempts)
{
    internal static TextLayoutDecision Placed(
        int segmentIndex,
        XYZ position,
        TextOutline outline,
        bool requiresLeader,
        int parallelAttempts,
        int perpendicularAttempts) =>
        new(segmentIndex, true, position, outline, requiresLeader, parallelAttempts, perpendicularAttempts);

    internal static TextLayoutDecision Missed(
        int segmentIndex,
        int parallelAttempts,
        int perpendicularAttempts) =>
        new(segmentIndex, false, XYZ.Zero, new TextOutline(XYZ.Zero, XYZ.BasisX, 0, 0), false, parallelAttempts, perpendicularAttempts);
}

internal sealed record TextLayoutInput(
    TextLayoutLine Line,
    TextOutlineSizing Sizing,
    TextLayoutOptions Options,
    IReadOnlyList<double> TextWidths,
    IReadOnlyList<PlanElementOutline> ElementObstacles,
    IReadOnlyList<PlanElementOutline> TextBoxes,
    IReadOnlyList<PlanarSegment> LeaderObstacles);

internal readonly record struct SegmentPlan(
    int SegmentIndex,
    bool IsFit,
    double Width,
    double Length,
    double AlongCenter,
    bool IsTerminal,
    double AlongU,
    double Module);

internal readonly record struct TextLayoutFrame(XYZ Along, XYZ Perpendicular)
{
    internal static TextLayoutFrame From(TextLayoutLine line)
    {
        XYZ along = line.Along.IsZeroLength()
            ? XYZ.BasisX
            : VectorHelper.CanonicalGridDirection(line.Along);
        XYZ perpendicular = line.Perpendicular.IsZeroLength()
            ? XYZ.BasisZ.CrossProduct(along)
            : line.Perpendicular.Normalize();
        return new TextLayoutFrame(along, perpendicular);
    }

    internal double Project(XYZ point) => point.DotProduct(Along);
}
