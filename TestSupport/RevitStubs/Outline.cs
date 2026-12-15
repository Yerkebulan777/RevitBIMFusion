namespace Autodesk.Revit.DB;

public sealed class Outline(XYZ minimumPoint, XYZ maximumPoint)
{
    public XYZ MinimumPoint { get; } = minimumPoint;

    public XYZ MaximumPoint { get; } = maximumPoint;

    // Revit API: outlines intersect when they overlap or come within tolerance.
    // Inclusive comparison: touching at exactly `tolerance` counts as intersecting.
    public bool Intersects(Outline outline, double tolerance) =>
        MinimumPoint.X <= (outline.MaximumPoint.X + tolerance)
        && (outline.MinimumPoint.X - tolerance) <= MaximumPoint.X
        && MinimumPoint.Y <= (outline.MaximumPoint.Y + tolerance)
        && (outline.MinimumPoint.Y - tolerance) <= MaximumPoint.Y
        && MinimumPoint.Z <= (outline.MaximumPoint.Z + tolerance)
        && (outline.MinimumPoint.Z - tolerance) <= MaximumPoint.Z;
}
