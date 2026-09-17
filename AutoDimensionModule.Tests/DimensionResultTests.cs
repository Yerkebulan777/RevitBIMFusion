using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionResultTests
{
    [Fact]
    public void PartialUnresolvedIsSuccessfulRibbonResultWithoutAbort()
    {
        string[] keys = Enumerable.Range(0, 511).Select(i => $"c:{i}").ToArray();
        var component = new LabelApplyComponentResult("g", LabelApplyStatus.NotApplied, false, keys);
        LabelViewApplyResult layout = LabelApply.Summarize([component], abortTransaction: false);
        DimensionResult result = DimensionResult.Partial(layout.Message);

        Assert.False(layout.Succeeded);
        Assert.True(layout.Partial);
        Assert.False(layout.AbortTransaction);
        Assert.Equal(511, layout.UnresolvedCount);
        Assert.True(result.IsPartial);
        Assert.True(result.IsSuccess);
        Assert.False(result.IsCancelled);
        Assert.Equal(layout.Message, result.Message);
    }

    [Fact]
    public void FailureAndCancelledAreNotSuccessfulRibbonResults()
    {
        DimensionResult failure = DimensionResult.Failure("Не удалось применить раскладку.");
        Assert.False(failure.IsSuccess);
        Assert.False(failure.IsPartial);
        Assert.False(failure.IsCancelled);

        DimensionResult cancelled = DimensionResult.Cancelled();
        Assert.False(cancelled.IsSuccess);
        Assert.False(cancelled.IsPartial);
        Assert.True(cancelled.IsCancelled);
    }
}
