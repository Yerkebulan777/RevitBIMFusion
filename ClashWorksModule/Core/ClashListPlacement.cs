using System.Text.RegularExpressions;

namespace ClashWorksModule.Core;

internal sealed record ClashListLevel(string Label, double Elevation)
{
    public static ClashListLevel Unassigned { get; } = new("Без уровня", double.PositiveInfinity);
}

internal sealed record ClashListPlacement(ClashListLevel Level, string GroupName)
{
    private static readonly Regex _section = new(@"(?<![\p{L}\p{Nd}])(?:ОВ|ВК|АР|КЖ|КР|OV|VK|AR|KZh|KJ|KR)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static ClashListPlacement Missing { get; } = new(ClashListLevel.Unassigned, "Локальный элемент не найден");

    public string GroupSortName => GroupName.ToUpperInvariant();

    public static bool? GroupBySystem(string modelName)
    {
        string? section = null;
        foreach (Match match in _section.Matches(modelName))
        {
            string matched = match.Value.ToUpperInvariant() switch
            {
                "OV" => "ОВ",
                "VK" => "ВК",
                "AR" => "АР",
                "KZH" or "KJ" => "КЖ",
                "KR" => "КР",
                var name => name,
            };
            if (section is not null && section != matched)
            {
                return null;
            }
            section = matched;
        }

        return section is null ? null : section is "ОВ" or "ВК";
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
