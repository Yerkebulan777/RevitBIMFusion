namespace AutoDimensionModule.Tests.RevitStubs;

public sealed class Outline(XYZ minimumPoint, XYZ maximumPoint)
{
    public XYZ MinimumPoint { get; } = minimumPoint;

    public XYZ MaximumPoint { get; } = maximumPoint;
}
