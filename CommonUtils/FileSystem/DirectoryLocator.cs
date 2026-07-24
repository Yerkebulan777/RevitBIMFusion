namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private static readonly string[] ColorSectionSuffixes = ["AR", "AS", "APT", "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK"];
    private static readonly string[] SectionAcronyms = ["AR", "AS", "APT", "KJ", "KR", "KG", "OV", "VK", "EOM", "EM", "PS", "SS", "OViK", "BIM"];

    /// <summary>Единственный источник соответствия команды экспорта и имени подпапки.
    /// Используется <c>ExportModule.Core.ExportRequest.ExportDirectory</c>.</summary>
    private static readonly IReadOnlyDictionary<string, string> ExportFolderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = "03_PDF",
        ["DWG"] = "02_DWG",
        ["NWC"] = "05_NWC",
        ["IFC"] = "07_IFC",
        ["DATA"] = "08_DATA",
    };

    /// <summary>Возвращает имя подпапки экспорта для кода команды (PDF/DWG/NWC/IFC/DATA).</summary>
    public static bool TryGetExportFolderName(string commandText, out string folderName)
    {
        if (ExportFolderNames.TryGetValue(commandText, out string? value))
        {
            folderName = value;
            return true;
        }

        folderName = string.Empty;
        return false;
    }

    /// <summary>
    /// Определяет базовую директорию экспорта по пути к RVT-файлу.
    /// </summary>
    public static string GetBaseDirectory(string revitFilePath, out string sectionName)
    {
        if (string.IsNullOrWhiteSpace(revitFilePath))
        {
            throw new ArgumentException("Revit file path is required.", nameof(revitFilePath));
        }

        string directoryPath = Path.GetDirectoryName(revitFilePath)
            ?? throw new ArgumentException("Revit file path must include a directory.", nameof(revitFilePath));
        var fileDirectory = new DirectoryInfo(directoryPath);

        for (DirectoryInfo? directory = fileDirectory; directory is not null; directory = directory.Parent)
        {
            if (Array.Exists(SectionAcronyms,
                    acronym => directory.Name.Contains($"_{acronym}", StringComparison.OrdinalIgnoreCase)))
            {
                sectionName = directory.Name;
                return directory.FullName;
            }
        }

        sectionName = fileDirectory.Name;
        return fileDirectory.FullName;
    }

    /// <summary>Проверяет секцию по уже вычисленному имени — без повторного обхода директорий.</summary>
    public static bool IsColorSection(string sectionName) =>
        Array.Exists(ColorSectionSuffixes, suffix => sectionName.Contains($"_{suffix}", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Создаёт директорию, если её нет.
    /// </summary>
    public static string EnsureCreated(string path) => !Directory.Exists(path) ? Directory.CreateDirectory(path).FullName : path;
}
