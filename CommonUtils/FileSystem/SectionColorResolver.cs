namespace CommonUtils.FileSystem;

/// <summary>Определяет цветность экспорта по папке раздела.</summary>
public static class SectionColorResolver
{
    private static readonly string[] _colorSectionSuffixes =
        ["AR", "AS", "APT", "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK"];

    /// <summary>Проверяет, относится ли путь к цветному разделу.</summary>
    public static bool IsColorEnabled(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return false;
        }

        string sectionName = new DirectoryInfo(DirectoryLocator.GetBaseDirectory(inputPath)).Name;
        return Array.Exists(
            _colorSectionSuffixes,
            suffix => sectionName.EndsWith($"_{suffix}", StringComparison.OrdinalIgnoreCase));
    }
}
