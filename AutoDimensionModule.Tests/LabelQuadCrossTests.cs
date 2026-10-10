using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LabelQuadCrossTests
{
    // Рамка повёрнута на 45°: полудлина 5 вдоль оси, полувысота 1 поперёк.
    private static readonly LabelQuad Rotated = new(new LabelPoint(0, 0), new LabelPoint(Math.Sqrt(0.5), Math.Sqrt(0.5)), 5, 1);

    // Точка в осях рамки: along — вдоль оси, across — поперёк.
    private static LabelPoint At(double along, double across) => Rotated.Center + (Rotated.Axis * along) + (Rotated.Up * across);

    // Коллизия — отрезок режет рамку дольше minLength. Касание торцом и отрезок вдоль грани — нет.
    [Theory]
    [InlineData(-10, 0, 10, 0, true)]
    [InlineData(0, -3, 0, 3, true)]
    [InlineData(-0.4, 0, 0.4, 0, false)]
    [InlineData(5, 0, 10, 0, false)]
    [InlineData(-10, 1, 10, 1, false)]
    [InlineData(0, 3, 0, 10, false)]
    public void SegmentCountsOnlyInsideTheRotatedOutline(double alongA, double acrossA, double alongB, double acrossB, bool expected) =>
        Assert.Equal(expected, Rotated.CrossedBy(At(alongA, acrossA), At(alongB, acrossB), minLength: 1));
}
