using System.Diagnostics.CodeAnalysis;

namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private static readonly string[] _colorSectionSuffixes = ["AR", "AS", "APT", "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK"];
    private static readonly string[] _sectionAcronyms = ["AR", "AS", "APT", "KJ", "KR", "KG", "OV", "VK", "EOM", "EM", "PS", "SS", "OViK", "BIM"];

    /// <summary>Единственный источник соответствия команды экспорта и имени подпапки. Используется
    /// <c>ExportModule.Core.ExportRequest.ExportFolderName</c> и <c>WorkerBridge.Commands.WorkerCommandHandler</c>
    /// (WorkerBridge не ссылается на ExportModule, поэтому таблица живёт в общем Tier 1).</summary>
    private static readonly IReadOnlyDictionary<string, string> _exportFolderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = "03_PDF",
        ["DWG"] = "02_DWG",
        ["NWC"] = "05_NWC",
        ["IFC"] = "06_IFC",
        ["DATA"] = "07_DATA",
    };

    /// <summary>Возвращает имя подпапки экспорта для кода команды (PDF/DWG/NWC/DATA).</summary>
    public static bool TryGetExportFolderName(string commandText, out string folderName) =>
        _exportFolderNames.TryGetValue(commandText, out folderName);

    /// <summary>
    /// Определяет базовую директорию экспорта по пути к RVT-файлу.
    /// </summary>
    public static string GetBaseDirectory(string revitFilePath, out string sectionName)
    {
        DirectoryInfo? fileDirectory = Directory.GetParent(revitFilePath);

        for (int idx = 0; idx < _sectionAcronyms.Length; idx++)
        {
            string sectionSuffix = $@"_{_sectionAcronyms[idx]}";

            DirectoryInfo? sectionDirectory = FindAncestor(fileDirectory, sectionSuffix);

            if (sectionDirectory is not null)
            {
                sectionName = sectionDirectory.Name;
                return sectionDirectory.FullName;
            }
        }

        sectionName = fileDirectory.Name;
        return fileDirectory.FullName;
    }

    public static bool IsColorEnabled(string inputPath)
    {
        _ = GetBaseDirectory(inputPath, out string sectionName);
        return Array.Exists(_colorSectionSuffixes, suffix => sectionName.Contains($"_{suffix}", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Находит ближайшую родительскую директорию с указанным именем.
    /// </summary>
    private static DirectoryInfo? FindAncestor(DirectoryInfo? directory, string name)
    {
        while (directory is not null)
        {
            if (directory.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return directory;
            }

            directory = directory.Parent;
        }

        return null;
    }

    /// <summary>
    /// Создаёт директорию, если её нет, и возвращает путь для цепочки вызовов.
    /// </summary>
    [return: NotNullIfNotNull(nameof(path))]
    public static string? EnsureCreated(string path) => Directory.CreateDirectory(path).FullName;



}
