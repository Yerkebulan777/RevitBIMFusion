using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Core;

public sealed record DimensionResult(bool IsSuccess, string Message)
{
    public bool IsComplete { get; init; } = IsSuccess;

    internal static DimensionResult FromLayout(LabelViewApplyResult applied, bool dimensionsComplete = true, bool visibilityCommitted = true, bool textCaptured = true)
        => new(applied.Succeeded || applied.Partial, applied.Message) { IsComplete = applied.Succeeded && dimensionsComplete && visibilityCommitted && textCaptured };

    internal static DimensionResult NoLines(bool existingOverlap)
        => new(true, existingOverlap
            ? "Пересекающиеся с существующими размеры пропущены; прежние размеры сохранены."
            : "Линии включённых групп не найдены; существующие размеры сохранены.") { IsComplete = false };

    internal static DimensionResult NoDimensions()
        => new(true, "Размеры не созданы; прежние размеры восстановлены.") { IsComplete = false };
}
