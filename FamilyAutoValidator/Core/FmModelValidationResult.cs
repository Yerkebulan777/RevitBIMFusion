namespace FamilyAutoValidator.Core;

/// <summary>Результат валидации одной модели: отчёт и итог либо ошибка.</summary>
public sealed record FmModelValidationResult(string FileName, int? Code, FmValidationSummary? Summary, string? Error, TimeSpan Duration)
{
    public bool Success => Error is null;
}
