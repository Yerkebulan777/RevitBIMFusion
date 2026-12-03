namespace FamilyAutoValidator.Core;

/// <summary>Итог валидации модели: количество семейств и системных типов, ошибки, процент, причины.</summary>
public sealed record FmValidationSummary
{
    public required int FamilyCount { get; init; }

    public required int FamilyErrorCount { get; init; }

    public required int TypeSizeCount { get; init; }

    public required int TypeSizeErrorCount { get; init; }

    public required double Percent { get; init; }

    public required IReadOnlyList<FmCauseCount> Causes { get; init; }

    public int TotalCount => FamilyCount + TypeSizeCount;

    public int TotalErrorCount => FamilyErrorCount + TypeSizeErrorCount;

    public string PercentText => Percent.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
}
