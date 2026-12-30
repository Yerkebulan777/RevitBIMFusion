using AutoDimensionModule.Pipeline;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RunCompletionTests
{
    [Fact]
    public void SuccessfulGroupReturnsTheVerdictResult()
    {
        var completed = new DimensionResult(true, "Размеры построены.") { IsComplete = true };

        DimensionResult result = new RunCompletion(true, true, RunOutcome.Proceed, 2, completed, "unused").Resolve();

        Assert.Equal(completed, result);
    }

    [Fact]
    public void SuccessfulGroupWithoutDimensionsReturnsTheDisabledNotice()
    {
        DimensionResult result = new RunCompletion(true, DimensionsEnabled: false, RunOutcome.Proceed, 3, null, "unused").Resolve();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsComplete);
        Assert.Equal("Создание размеров отключено; существующие размеры сохранены.", result.Message);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(0, false)]
    public void NoLinesWinsOverNoDimensionsAndFailure(int skippedExisting, bool existingOverlap)
    {
        DimensionResult result = new RunCompletion(false, true, RunOutcome.NoLines, skippedExisting, null, "failure").Resolve();

        Assert.Equal(DimensionResult.NoLines(existingOverlap), result);
    }

    [Fact]
    public void NoDimensionsWinsOverFailure()
    {
        DimensionResult result = new RunCompletion(false, true, RunOutcome.NoDimensions, 0, null, "failure").Resolve();

        Assert.Equal(DimensionResult.NoDimensions(), result);
    }

    [Fact]
    public void FailureCarriesTheRollbackMessage()
    {
        DimensionResult result = new RunCompletion(false, true, RunOutcome.Failure, 0, null, "Не удалось сохранить размеры. Изменения вида отменены.").Resolve();

        Assert.False(result.IsSuccess);
        Assert.Equal("Не удалось сохранить размеры. Изменения вида отменены.", result.Message);
    }
}
