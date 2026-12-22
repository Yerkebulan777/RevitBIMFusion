namespace FamilyAutoValidator.Core;

/// <summary>Результат успешной проверки одной модели.</summary>
public sealed record FmValidationRun(FmValidationSummary Summary, FmProject Project, int PackageNumber, string ModelTitle, string ReportPath, string? ProjectWarning);
