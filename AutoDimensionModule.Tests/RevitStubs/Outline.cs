namespace Autodesk.Revit.DB;

public sealed class Outline(XYZ minimumPoint, XYZ maximumPoint)
{
    public XYZ MinimumPoint { get; } = minimumPoint;

    public XYZ MaximumPoint { get; } = maximumPoint;
}
