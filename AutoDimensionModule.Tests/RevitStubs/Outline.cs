// WHY: тот же контракт, что у XYZ — namespace Autodesk.Revit.DB, не RevitStubs.
namespace Autodesk.Revit.DB;

public sealed class Outline(XYZ minimumPoint, XYZ maximumPoint)
{
    public XYZ MinimumPoint { get; } = minimumPoint;

    public XYZ MaximumPoint { get; } = maximumPoint;
}
