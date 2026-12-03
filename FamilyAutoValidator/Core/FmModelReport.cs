namespace FamilyAutoValidator.Core;

/// <summary>Данные шапки отчёта по модели.</summary>
public sealed record FmModelReport(string ModelTitle, FmProject? Project, int PackageNumber, DateTime CheckTime, IReadOnlyList<FmFamilyEntry> Families, FmValidationSummary Summary);
