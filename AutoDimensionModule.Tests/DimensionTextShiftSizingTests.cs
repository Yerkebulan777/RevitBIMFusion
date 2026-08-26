using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextShiftSizingTests
{
    [Fact]
    public void ConvertsPaperTextPropertiesToModelSpace()
    {
        DimensionTextShiftSizing sizing = DimensionTextShiftSizing.FromTextProperties(
            textSizeFt: 0.01,
            clearanceFt: 0.002,
            viewScale: 100);

        Assert.Equal(3.0, sizing.MeasureWidth("1234"), precision: 9);
    }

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

    [Fact]
    public void TextHeightUsesTextSizeAndBothMargins()
    {
        var sizing = new DimensionTextShiftSizing(CharacterWidthFt: 0.065, ClearanceFt: 0.02);

        Assert.Equal(0.14, sizing.TextHeightFt, precision: 9);
    }
}
