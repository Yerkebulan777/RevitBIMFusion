namespace AutoDimensionModule.Pipeline;

/// <summary>Outcome of the phase sequence inside the run's transaction group: keep going, or stop with a reason.</summary>
internal enum RunOutcome
{
    Proceed,
    NoLines,
    NoDimensions,
    Failure,
}

/// <summary>
/// The post-group dispatch of a dimensioning run: a failed group resolves NoLines, then NoDimensions, then the failure;
/// a successful group returns the verdict result, or the dimensions-disabled notice.
/// </summary>
internal sealed record RunCompletion(
    bool GroupSucceeded,
    bool DimensionsEnabled,
    RunOutcome Outcome,
    int SkippedExisting,
    DimensionResult? Completed,
    string Failure)
{
    internal DimensionResult Resolve()
    {
        if (GroupSucceeded)
        {
            return DimensionsEnabled
                ? Completed!
                : new DimensionResult(true, "Создание размеров отключено; существующие размеры сохранены.") { IsComplete = false };
        }

        return Outcome switch
        {
            RunOutcome.NoLines => DimensionResult.NoLines(SkippedExisting > 0),
            RunOutcome.NoDimensions => DimensionResult.NoDimensions(),
            _ => new DimensionResult(false, Failure),
        };
    }
}
