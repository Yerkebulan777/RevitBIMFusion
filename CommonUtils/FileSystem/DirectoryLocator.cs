using System.Diagnostics.CodeAnalysis;
using System.IO;

namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private static readonly string[] _sectionAcronyms = { "AR", "AS", "APT", "KJ", "KR", "KG", "OV", "VK", "EOM", "EM", "PS", "SS", "OViK", "BIM" };

    /// <summary>Ищет директорию по шаблону в родителе указанного пути. Возвращает null, если не найдено.</summary>
    public static string? TryFindDirectoryByPattern(string filePath, string pattern)
    {
        SearchOption opt = SearchOption.TopDirectoryOnly;
        DirectoryInfo? dirInfo = Directory.GetParent(filePath);
        return dirInfo?.FindFolder(pattern, opt);
    }

    /// <summary>Находит родительскую папку проекта по шаблону. Если не найдено — возвращает родительскую директорию.</summary>
    public static string LocateDirectory(string filePath, string pattern)
    {
        SearchOption opt = SearchOption.TopDirectoryOnly;
        DirectoryInfo? dirInfo = Directory.GetParent(filePath);
        return dirInfo == null ? (Path.GetDirectoryName(filePath) ?? filePath) : (dirInfo.FindFolder(pattern, opt) ?? dirInfo.FullName);
    }

    /// <summary>Находит папку по маске.</summary>
    private static string? FindFolder(this DirectoryInfo dirInfo, string pattern, SearchOption opt) => Directory.GetDirectories(dirInfo.FullName, pattern, opt).FirstOrDefault();

    /// <summary>Определяет директорию для сохранения файлов раздела.</summary>
    public static string DetermineDirectory(string filePath, string folderName)
    {
        string sectionPath = LocateSectionDirectory(filePath);
        string targetDirectory = Path.Combine(sectionPath, folderName);
        _ = Directory.CreateDirectory(targetDirectory);
        return targetDirectory;
    }

    /// <summary>Определяет директорию раздела по пути к файлу.</summary>
    private static string LocateSectionDirectory(string filePath)
    {
        foreach (string section in _sectionAcronyms)
        {
            string? foundPath = TryFindDirectoryByPattern(filePath, section);

            if (foundPath is not null)
            {
                return foundPath;
            }
        }

        DirectoryInfo? dirInfo = Directory.GetParent(filePath);
        string? parentPath = dirInfo?.Parent?.FullName;
        string? grandParentPath = parentPath != null ? Path.GetDirectoryName(parentPath) : null;
        return grandParentPath ?? parentPath ?? dirInfo?.FullName ?? Path.GetDirectoryName(filePath) ?? filePath;
    }

    /// <summary>Создаёт директорию, если её нет, и возвращает путь для цепочки вызовов.</summary>
    [return: NotNullIfNotNull(nameof(path))]
    public static string? EnsureCreated(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        _ = Directory.CreateDirectory(path);
        return path;
    }
}
