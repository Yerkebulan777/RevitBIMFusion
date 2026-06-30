using System.Diagnostics.CodeAnalysis;

namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private static readonly string[] _colorSectionSuffixes = ["AR", "AS", "APT", "OV", "VK", "EOM", "EM", "PS", "SS", "OVIK"];
    private static readonly string[] _sectionAcronyms = { "AR", "AS", "APT", "KJ", "KR", "KG", "OV", "VK", "EOM", "EM", "PS", "SS", "OViK", "BIM" };

    /// <summary>
    /// Определяет базовую директорию экспорта по пути к RVT-файлу.
    /// </summary>
    public static string GetBaseDirectory(string revitFilePath,  out string sectionName)
    {
        DirectoryInfo fileDirectory = Directory.GetParent(revitFilePath);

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
        GetBaseDirectory(inputPath, out string sectionName);
        return Array.Exists(_colorSectionSuffixes, suffix => sectionName.Contains($"_{suffix}", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Находит ближайшую родительскую директорию с указанным именем.
    /// </summary>
    private static DirectoryInfo? FindAncestor(DirectoryInfo directory, string name)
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
    public static string? EnsureCreated(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        return Directory.CreateDirectory(path).FullName;
    }


}
