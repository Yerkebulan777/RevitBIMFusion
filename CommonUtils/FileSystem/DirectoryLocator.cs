namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private static readonly string[] _sectionSearchKeys =
    [
        "_AR", "_AS", "_APT",
        "_KJ", "_KR", "_KG",
        "_EOM", "_EM", "_PS", "_SS",
        "_OV", "_VK", "_OVIK",
        "_BIM"
    ];

    private static readonly IReadOnlyDictionary<string, string> _exportFolderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = "03_PDF",
        ["DWG"] = "02_DWG",
        ["NWC"] = "05_NWC",
        ["IFC"] = "07_IFC",
        ["DATA"] = "08_DATA",
        ["VRPACK"] = "10_VRPACK",
    };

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

    public static string GetBaseDirectory(string revitFilePath, out string sectionName, out string? subfolder)
    {
        subfolder = null;
        sectionName = string.Empty;

        if (Path.GetDirectoryName(revitFilePath) is not string directoryPath)
        {
            throw new ArgumentException("Revit file path wrong.", nameof(revitFilePath));
        }

        var fileDirectory = new DirectoryInfo(directoryPath);
        DirectoryInfo? folderBelowSection = null;
        DirectoryInfo? folderBelowRvt = null;

        foreach (DirectoryInfo directory in EnumerateSelfAndParents(fileDirectory))
        {
            if (FindSectionKey(directory.Name) is not null)
            {
                sectionName = GetProjectSection(directory.Name);

                if (folderBelowSection?.Name.EndsWith("_RVT", StringComparison.OrdinalIgnoreCase) == true)
                {
                    subfolder = folderBelowRvt?.Name;
                }

                return directory.FullName;
            }

            folderBelowRvt = folderBelowSection;
            folderBelowSection = directory;
        }

        sectionName = GetProjectSection(fileDirectory.Name);
        return fileDirectory.FullName;
    }

    public static IEnumerable<DirectoryInfo> EnumerateSelfAndParents(DirectoryInfo? directory)
    {
        for (; directory is not null; directory = directory.Parent)
        {
            yield return directory;
        }
    }

    /// <summary>Returns direct child directories without following reparse points.</summary>
    public static IEnumerable<DirectoryInfo> GetSubdirectories(DirectoryInfo directory)
    {
        try
        {
            return directory.GetDirectories().Where(child => (child.Attributes & FileAttributes.ReparsePoint) == 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Раздел по части имени модели или папки (…_VK01_… → MEP); <see langword="null"/>, если раздела в имени нет.</summary>
    public static string? FindNameSection(string name)
    {
        return name.Split('_')
            .Select(part => GetProjectSection("_" + part.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')))
            .FirstOrDefault(section => section != "BIM");
    }

    internal static string GetProjectSection(string sectionName)
    {
        return FindSectionKey(sectionName) switch
        {
            "_AR" or "_AS" or "_APT" => "ARC",
            "_OV" or "_VK" or "_OVIK" => "MEP",
            "_KJ" or "_KR" or "_KG" => "STR",
            "_EOM" or "_EM" => "ELE",
            "_PS" or "_SS" => "ELV",
            _ => "BIM"
        };
    }

    internal static string? FindSectionKey(string sectionName)
    {
        for (int idx = 0; idx < _sectionSearchKeys.Length; idx++)
        {
            string sectionKey = _sectionSearchKeys[idx];

            if (sectionName.EndsWith(sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                return sectionKey;
            }
        }

        return null;
    }


    public static string CreateTempDirectory()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"RBF-{Guid.NewGuid():N}");
        return Directory.CreateDirectory(tempDir).FullName;
    }



}
