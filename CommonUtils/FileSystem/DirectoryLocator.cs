namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private static readonly string[] _sectionSearchKeys =
    [
        "_AR", "_AS", "_APT",
        "_KJ", "_KR", "_KG",
        "_EOM", "_EM", "_PS", "_SS",
        "_OV", "_VK", "_OViK", "_OVIK",
        "_BIM"
    ];

    private static readonly IReadOnlyDictionary<string, string> _exportFolderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = "03_PDF",
        ["DWG"] = "02_DWG",
        ["NWC"] = "05_NWC",
        ["IFC"] = "07_IFC",
        ["DATA"] = "08_DATA",
    };

    /// <summary>Возвращает имя подпапки экспорта для кода команды (PDF/DWG/NWC/IFC/DATA).</summary>
    public static bool TryGetExportFolderName(string? commandText, out string folderName)
    {
        if (commandText is not null && _exportFolderNames.TryGetValue(commandText, out string? value))
        {
            folderName = value;
            return true;
        }

        folderName = string.Empty;
        return false;
    }

    public static string GetBaseDirectory(string revitFilePath, out string sectionName)
    {
        if (Path.GetDirectoryName(revitFilePath) is string directoryPath)
        {
            var fileDirectory = new DirectoryInfo(directoryPath);

            for (DirectoryInfo? directory = fileDirectory; directory is not null; directory = directory.Parent)
            {
                if (FindSectionKey(directory.Name) is not null)
                {
                    sectionName = GetProjectSection(directory.Name);
                    return directory.FullName;
                }
            }

            sectionName = GetProjectSection(fileDirectory.Name);
            return fileDirectory.FullName;
        }

        throw new ArgumentException("Revit file path wrong.", nameof(revitFilePath));
    }

    public static string GetRelativeSubfolder(string revitFilePath, string baseDirectory)
    {
        if (Path.GetDirectoryName(revitFilePath) is not string directoryPath)
        {
            return string.Empty;
        }

        string prefix = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string fileDir = Path.GetFullPath(directoryPath);
        return fileDir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? fileDir[prefix.Length..]
            : string.Empty;
    }

    /// <summary>
    /// Международный код раздела (ISO 19650-style):
    /// </summary>
    public static string GetProjectSection(string sectionName)
    {
        return FindSectionKey(sectionName) switch
        {
            "_AR" or "_AS" or "_APT" => "ARC",              // Architectural 
            "_OV" or "_VK" or "_OViK" or "_OVIK" => "MEP",  // Mechanical & Plumbing 
            "_KJ" or "_KR" or "_KG" => "STR",               // Structural
            "_EOM" or "_EM" => "ELE",                       // Electrical 
            "_PS" or "_SS" => "ELV",                        // Extra-Low Voltage 
            _ => "BIM"                                      // BIM 
        };
    }

    public static string? FindSectionKey(string sectionName)
    {
        for (int idx = 0; idx < _sectionSearchKeys.Length; idx++)
        {
            string sectionKey = _sectionSearchKeys[idx];

            if (sectionName.Contains(sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                return sectionKey;
            }
        }
        return null;
    }


    // Directory.CreateDirectory идемпотентна: существующая папка не ошибка, возвращает её DirectoryInfo.
    public static string EnsureCreated(string path) => Directory.CreateDirectory(path).FullName;


    /// <summary>
    /// Создаёт уникальную временную директорию для одного запуска экспорта.
    /// </summary>
    public static string CreateTempDirectory()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"RBF-{Guid.NewGuid():N}");
        return EnsureCreated(tempDir);
    }



}
