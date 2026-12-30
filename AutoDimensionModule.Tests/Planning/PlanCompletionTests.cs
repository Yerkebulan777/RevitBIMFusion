using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Planning;
using AutoDimensionModule.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanCompletionTests
{
    private static readonly PlanVerification.CompletionState _complete = new(
        LabelApply.SummarizeResults([], abortTransaction: false), true, true, 0, 0);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CleanRunCompletesWithOrWithoutForecast(bool hasForecast)
    {
        PlanVerification.Creation? creation = hasForecast ? new(false, [], 0, 0) : null;
        var completion = Complete(creation);

        Assert.True(completion.QualityComplete);
        Assert.True(completion.Result.IsSuccess);
        Assert.True(completion.Result.IsComplete);
        Assert.Equal(_complete.Layout.Message, completion.Result.Message);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void CleanApplyDoesNotEraseCreationMismatch(bool regressed, bool onlyForecast, bool onlyFact)
    {
        var creation = new PlanVerification.Creation(regressed, [], 0, 0)
        {
            OnlyForecast = onlyForecast ? ["a×b"] : [],
            OnlyFact = onlyFact ? ["a×b"] : [],
        };

        var completion = Complete(creation);

        Assert.False(completion.QualityComplete);
        Assert.True(completion.Result.IsSuccess);
        Assert.False(completion.Result.IsComplete);
        Assert.Equal("Размеры сохранены. Есть замечания к качеству; подробности в журнале.", completion.Result.Message);
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 1)]
    public void NonRegressingApplyStillRequiresNoUnresolvedConflictsOrUnreadText(int unresolved, int conflicts, int unread)
    {
        var completion = Complete(
            actual: new(unresolved, conflicts, unread),
            baseline: new PlanKey(2, 2, 0, 0));

        Assert.False(completion.QualityComplete);
        Assert.True(completion.Result.IsSuccess);
        Assert.False(completion.Result.IsComplete);
    }

    [Theory]
    [InlineData(0, 0, 0, true)]
    [InlineData(1, 0, 1, true)]
    [InlineData(1, 0, 0, false)]
    [InlineData(0, 1, 0, false)]
    public void DuplicateFacesAndIncreasedCrossingsPreventCompletion(int crossings, int duplicates, int baselineCrossings, bool complete)
    {
        var measurements = new PlanVerification.Measurements([], [], 0)
        {
            X = crossings,
            DuplicateFaces = duplicates,
        };

        var completion = Complete(measurements: measurements, baseline: new PlanKey(0, 0, 0, baselineCrossings));

        Assert.False(measurements.MustRollback);
        Assert.Equal(complete, completion.QualityComplete);
        Assert.Equal(complete, completion.Result.IsComplete);
        Assert.True(completion.Result.IsSuccess);
    }

    [Fact]
    public void PreservedDuplicateDoesNotPreventCompletionButNewDuplicateDoes()
    {
        var baseline = new PlanKey(0, 0, 0, 0, D: -1);
        var measurements = new PlanVerification.Measurements([], [], 0) { DuplicateFaces = 1 };
        Assert.True(Complete(measurements: measurements, baseline: baseline).QualityComplete);
        Assert.False(Complete(measurements: measurements with { HasNewDuplicates = true }, baseline: baseline).QualityComplete);
    }
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void IncompleteCreationOrCapturePreventsCompletion(bool dimensionsComplete, bool textCaptured)
    {
        var completion = Complete(state: _complete with
        {
            DimensionsComplete = dimensionsComplete,
            TextCaptured = textCaptured,
        });

        Assert.False(completion.QualityComplete);
        Assert.True(completion.Result.IsSuccess);
        Assert.False(completion.Result.IsComplete);
    }

    [Theory]
    [InlineData(0, false, "Существующие размеры сохранены; проверьте общее качество размеров.")]
    [InlineData(0, true, "Существующие размеры сохранены; проверьте общее качество размеров.")]
    [InlineData(1, true, "Существующие размеры сохранены. Пересекающиеся цепочки пропущены; проверьте итоговое качество.")]
    public void ExistingDimensionsKeepPriorityOverOtherQualityMessages(int skipped, bool captureMissing, string message)
    {
        var completion = Complete(state: _complete with
        {
            ExistingCount = 1,
            SkippedExisting = skipped,
            TextCaptured = !captureMissing,
        });

        Assert.False(completion.QualityComplete);
        Assert.True(completion.Result.IsSuccess);
        Assert.False(completion.Result.IsComplete);
        Assert.Equal(message, completion.Result.Message);
    }

    [Fact]
    public void PartialLayoutKeepsRibbonSuccessAndItsMessageWhenQualityChecksPass()
    {
        var component = new LabelApplyComponentResult(LabelApplyStatus.NotApplied, false, ["c:1"]);
        LabelViewApplyResult layout = LabelApply.SummarizeResults([component], abortTransaction: false);

        var completion = Complete(state: _complete with { Layout = layout });

        Assert.True(completion.QualityComplete);
        Assert.True(completion.Result.IsSuccess);
        Assert.False(completion.Result.IsComplete);
        Assert.Equal(layout.Message, completion.Result.Message);
    }

    [Fact]
    public void FailedLayoutDoesNotBecomeSuccessfulWhenQualityNeedsReview()
    {
        LabelViewApplyResult layout = LabelApply.SummarizeResults([], abortTransaction: true);

        var completion = Complete(state: _complete with { Layout = layout, DimensionsComplete = false });

        Assert.False(completion.QualityComplete);
        Assert.False(completion.Result.IsSuccess);
        Assert.False(completion.Result.IsComplete);
    }

    private static (bool QualityComplete, DimensionResult Result) Complete(PlanVerification.Creation? creation = null, PlanVerification.CompletionState? state = null, PlanVerification.Applied? actual = null, PlanVerification.Measurements? measurements = null, PlanKey? baseline = null)
        => PlanVerification.CompleteRun(creation, baseline ?? default, actual ?? default, measurements ?? new([], [], 0), state ?? _complete);
}
