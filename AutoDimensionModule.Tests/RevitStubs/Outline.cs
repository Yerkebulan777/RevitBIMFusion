namespace Autodesk.Revit.DB;

public sealed class Outline(XYZ minimumPoint, XYZ maximumPoint)
{
    public XYZ MinimumPoint { get; } = minimumPoint;

    public XYZ MaximumPoint { get; } = maximumPoint;

    // Revit API: outlines intersect when they overlap or come within tolerance.
    // Inclusive comparison: touching at exactly `tolerance` counts as intersecting.
    public bool Intersects(Outline outline, double tolerance)
    {
        XYZ otherMin = outline.MinimumPoint;
        XYZ otherMax = outline.MaximumPoint;
        return MinimumPoint.X <= (otherMax.X + tolerance)
            && (otherMin.X - tolerance) <= MaximumPoint.X
            && MinimumPoint.Y <= (otherMax.Y + tolerance)
            && (otherMin.Y - tolerance) <= MaximumPoint.Y
            && MinimumPoint.Z <= (otherMax.Z + tolerance)
            && (otherMin.Z - tolerance) <= MaximumPoint.Z;
    }
}
