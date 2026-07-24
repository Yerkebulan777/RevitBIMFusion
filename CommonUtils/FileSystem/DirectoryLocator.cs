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
                    sectionName = directory.Name;
                    return directory.FullName;
                }
            }

            sectionName = GetProjectSection(fileDirectory.Name);
            return fileDirectory.FullName;
        }

        throw new ArgumentException("Revit file path wrong.", nameof(revitFilePath));
    }


    public static bool IsColorSection(string sectionName) => GetProjectSection(sectionName) is "AR" or "OViK" or "EL";


    private static string GetProjectSection(string sectionName)
    {
        return FindSectionKey(sectionName) switch
        {
            "_AR" or "_AS" or "_APT" => "AR",
            "_KJ" or "_KR" or "_KG" => "KG",
            "_EOM" or "_EM" or "_PS" or "_SS" => "EL",
            "_OV" or "_VK" or "_OViK" or "_OVIK" => "OViK",
            _ => "BIM"
        };
    }


    private static string? FindSectionKey(string sectionName)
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


    public static string EnsureCreated(string path) => !Directory.Exists(path) ? Directory.CreateDirectory(path).FullName : path;
}
