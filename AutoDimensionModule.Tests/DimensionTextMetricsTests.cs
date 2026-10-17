using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionTextMetricsTests
{
    [Fact]
    public void ReadsTypeOnceAndCachesByElementId()
    {
        var metrics = new DimensionTextMetrics(100);
        var type = new DimensionType(new ElementId(1), 0.01, 0.8);
        var sameId = new DimensionType(new ElementId(1), 0.02, 1.2);

        LabelMetrics first = metrics.Get(type);

        Assert.Equal(first, metrics.Get(type));
        Assert.Equal(first, metrics.Get(sameId));
        Assert.Equal(3, type.ParameterReads);
        Assert.Equal(0, sameId.ParameterReads);
        Assert.Equal(LabelLayoutConfig.ReferenceHeightFactor, first.Height, 9);
        Assert.Equal(0.8 * LabelLayoutConfig.FontAspectRatio * LabelLayoutConfig.SampleCharCount, first.Width, 9);
        Assert.Equal(LabelLayoutConfig.TextLineGapHeightFactor, first.TextOffset, 9);
    }

    [Fact]
    public void DifferentTypesAndViewScalesHaveSeparateMetrics()
    {
        var metrics = new DimensionTextMetrics(100);
        var otherScale = new DimensionTextMetrics(50);
        var first = new DimensionType(new ElementId(1), 0.01, 1);
        var second = new DimensionType(new ElementId(2), 0.02, 0.8);

        LabelMetrics firstMetrics = metrics.Get(first);
        LabelMetrics secondMetrics = metrics.Get(second);
        LabelMetrics scaledMetrics = otherScale.Get(first);

        Assert.Equal(firstMetrics.Height * 2, secondMetrics.Height, 9);
        Assert.Equal(firstMetrics.Width * 1.6, secondMetrics.Width, 9);
        Assert.Equal(firstMetrics.Height / 2, scaledMetrics.Height, 9);
        Assert.Equal(firstMetrics.TextOffset / 2, scaledMetrics.TextOffset, 9);
    }

    [Fact]
    public void FailedReadKeepsTypeContextAndDoesNotPopulateCache()
    {
        var metrics = new DimensionTextMetrics(100);
        var type = new DimensionType(new ElementId(1), 0, 1);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => metrics.Get(type));

        Assert.Contains("TEXT_SIZE", error.Message);
        Assert.Contains(type.Name, error.Message);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        type.Parameters[BuiltInParameter.TEXT_SIZE] = 0.01;
        Assert.True(metrics.Get(type).Height > 0);
        Assert.Equal(6, type.ParameterReads);
    }

    [Fact]
    public void TypeTextOffsetExtendsReferenceDownwardsWithoutRaisingTop()
    {
        var metrics = new DimensionTextMetrics(100);
        LabelMetrics plain = metrics.Get(new DimensionType(new ElementId(1), 0.01, 1));
        LabelMetrics shifted = metrics.Get(new DimensionType(new ElementId(2), 0.01, 1, textOffset: 0.02));
        double offset = 0.02 * 100;

        Assert.Equal(plain.Height + offset, shifted.Height, 9);
        Assert.Equal(plain.BottomOffset + offset, shifted.BottomOffset, 9);
        Assert.Equal(plain.TopPad, shifted.TopPad, 9);
        // Верх эталона (низ глифа плюс верхний пад) остаётся на месте.
        Assert.Equal(plain.TextOffset, shifted.TextOffset, 9);
        Assert.Equal(
            plain.TextOffset - plain.BottomOffset + plain.Height,
            shifted.TextOffset - shifted.BottomOffset + shifted.Height,
            9);
    }
}
