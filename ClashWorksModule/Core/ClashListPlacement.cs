using System.Text.RegularExpressions;

namespace ClashWorksModule.Core;

internal sealed record ClashListLevel(string Label, double Elevation)
{
    public static ClashListLevel Unassigned { get; } = new("Без уровня", double.PositiveInfinity);
}

internal sealed record ClashListPlacement(ClashListLevel Level, string GroupName)
{
    private static readonly Regex _systemSection = new(@"(?<![\p{L}\p{Nd}])(?:ОВ|ВК|OV|VK)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex _elementSection = new(@"(?<![\p{L}\p{Nd}])(?:АР|КЖ|КР|AR|KZh|KJ|KR)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static ClashListPlacement Missing { get; } = new(ClashListLevel.Unassigned, "Локальный элемент не найден");

    public static bool? GroupBySystem(string modelName)
    {
        bool systems = _systemSection.IsMatch(modelName);
        bool elements = _elementSection.IsMatch(modelName);
        return systems == elements ? null : systems;
    }

    public static string GroupLabel(bool? bySystem, string? systemName, string elementName, long id)
    {
        string? system = string.IsNullOrWhiteSpace(systemName) ? null : systemName!.Trim();
        if (bySystem ?? (system is not null))
        {
            return system is null ? "Без системы" : $"Система: {system}";
        }
        return $"{elementName} · ID {id}";
    }
}
