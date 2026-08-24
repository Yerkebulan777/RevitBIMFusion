using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextShiftSizingTests
{
    [Fact]
    public void MeasuresActualValueStringWidthIncludingClearance()
    {
        var sizing = new DimensionTextShiftSizing(CharacterWidthFt: 0.1, ClearanceFt: 0.02);

        double width = sizing.MeasureWidth("1234");

        Assert.Equal(0.44, width, precision: 9);
    }

    [Fact]
    public void DoesNotMeasureEmptyValueString()
    {
        var sizing = new DimensionTextShiftSizing(CharacterWidthFt: 0.1, ClearanceFt: 0.02);

        Assert.Equal(0, sizing.MeasureWidth(null));
        Assert.Equal(0, sizing.MeasureWidth(string.Empty));
    }
}
