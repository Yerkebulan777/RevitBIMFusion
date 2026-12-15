using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionResultTests
{
    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void WorkerRequiresCompleteCreationCaptureAndVisibility(bool dimensionsComplete, bool visibilityCommitted, bool textCaptured, bool complete)
    {
        LabelViewApplyResult layout = LabelApply.SummarizeResults([], abortTransaction: false);
        DimensionResult result = DimensionResult.FromLayout(layout, dimensionsComplete, visibilityCommitted, textCaptured);
        Assert.True(result.IsSuccess);
        Assert.Equal(complete, result.IsComplete);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoLinesNeverReportsComplete(bool existingOverlap)
    {
        DimensionResult result = DimensionResult.NoLines(existingOverlap);
        Assert.True(result.IsSuccess);
        Assert.False(result.IsComplete);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    public void NoCreatedDimensionsNeverReportsComplete()
    {
        DimensionResult result = DimensionResult.NoDimensions();
        Assert.True(result.IsSuccess);
        Assert.False(result.IsComplete);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    public void PartialUnresolvedIsSuccessfulRibbonResultWithoutAbort()
    {
        string[] keys = Enumerable.Range(0, 511).Select(i => $"c:{i}").ToArray();
        var component = new LabelApplyComponentResult(LabelApplyStatus.NotApplied, false, keys);
        LabelViewApplyResult layout = LabelApply.SummarizeResults([component], abortTransaction: false);
        DimensionResult result = DimensionResult.FromLayout(layout);

        Assert.False(layout.Succeeded);
        Assert.True(layout.Partial);
        Assert.False(layout.AbortTransaction);
        Assert.Equal(511, layout.UnresolvedCount);
        Assert.True(result.IsSuccess);
        Assert.False(result.IsComplete);
        Assert.Equal(layout.Message, result.Message);
    }
}
