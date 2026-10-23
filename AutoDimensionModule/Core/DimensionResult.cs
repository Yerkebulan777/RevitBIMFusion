using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Core;

public sealed record DimensionResult(bool IsSuccess, string Message)
{
    public bool IsComplete { get; init; } = IsSuccess;

    internal static DimensionResult FromLayout(LabelViewApplyResult applied, bool dimensionsComplete = true, bool visibilityCommitted = true, bool textCaptured = true)
        => new(applied.Succeeded || applied.Partial, applied.Message) { IsComplete = applied.Succeeded && dimensionsComplete && visibilityCommitted && textCaptured };
}
