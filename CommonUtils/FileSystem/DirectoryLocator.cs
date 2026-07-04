namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private static readonly string[] _colorSectionSuffixes = ["AR", "AS", "APT", "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK"];
    private static readonly string[] _sectionAcronyms = ["AR", "AS", "APT", "KJ", "KR", "KG", "OV", "VK", "EOM", "EM", "PS", "SS", "OViK", "BIM"];

    /// <summary>Единственный источник соответствия команды экспорта и имени подпапки.
    /// Используется <c>ExportModule.Core.ExportRequest.GetExportDirectory</c>.</summary>
    private static readonly IReadOnlyDictionary<string, string> _exportFolderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = "03_PDF",
        ["DWG"] = "02_DWG",
        ["NWC"] = "05_NWC",
        ["IFC"] = "06_IFC",
        ["DATA"] = "07_DATA",
    };

    /// <summary>Возвращает имя подпапки экспорта для кода команды (PDF/DWG/NWC/DATA).</summary>
    public static bool TryGetExportFolderName(string commandText, out string folderName)
    {
        if (_exportFolderNames.TryGetValue(commandText, out string? value))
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
            if (Array.Exists(_sectionAcronyms,
                    acronym => directory.Name.Contains($"_{acronym}", StringComparison.OrdinalIgnoreCase)))
            {
                sectionName = directory.Name;
                return directory.FullName;
            }
        }

        sectionName = fileDirectory.Name;
        return fileDirectory.FullName;
    }

    public static bool IsColorEnabled(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return false;
        }

        _ = GetBaseDirectory(inputPath, out string sectionName);
        return IsColorSection(sectionName);
    }

    /// <summary>Проверяет секцию по уже вычисленному имени — без повторного обхода директорий.</summary>
    public static bool IsColorSection(string sectionName) =>
        Array.Exists(_colorSectionSuffixes, suffix => sectionName.Contains($"_{suffix}", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Создаёт директорию, если её нет.
    /// </summary>
    public static string EnsureCreated(string path) => !Directory.Exists(path) ? Directory.CreateDirectory(path).FullName : path;
}
