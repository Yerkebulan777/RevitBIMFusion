using System.Diagnostics.CodeAnalysis;

namespace CommonUtils.FileSystem;

public static class DirectoryLocator
{
    private const string ProjectFolderName = "01_PROJECT";
    private const string ExportFolderName = "Export";
    private static readonly string[] _sectionAcronyms = { "AR", "AS", "APT", "KJ", "KR", "KG", "OV", "VK", "EOM", "EM", "PS", "SS", "OViK", "BIM" };

    /// <summary>Определяет директорию проекта по пути к файлу.</summary>
    public static string GetProjectDirectory(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path is required.", nameof(filePath));
        }

        DirectoryInfo? projectDirectory = FindAncestor(Directory.GetParent(filePath), ProjectFolderName);
        return projectDirectory?.FullName ?? Path.GetDirectoryName(filePath) ?? filePath;
    }

    /// <summary>Определяет базовую директорию экспорта по пути к RVT-файлу.</summary>
    public static string GetBaseExportDirectory(string revitFilePath)
    {
        if (string.IsNullOrWhiteSpace(revitFilePath))
        {
            throw new ArgumentException("Revit file path is required.", nameof(revitFilePath));
        }

        DirectoryInfo? fileDirectory = Directory.GetParent(revitFilePath);
        DirectoryInfo? projectDirectory = FindAncestor(fileDirectory, ProjectFolderName);

        if (projectDirectory is not null)
        {
            DirectoryInfo? current = fileDirectory;

            while (current is not null
                && !string.Equals(current.Parent?.FullName, projectDirectory.FullName, StringComparison.OrdinalIgnoreCase))
            {
                current = current.Parent;
            }

            if (current is not null && _sectionAcronyms.Any(section =>
                current.Name.Equals(section, StringComparison.OrdinalIgnoreCase)
                || current.Name.EndsWith("_" + section, StringComparison.OrdinalIgnoreCase)))
            {
                return current.FullName;
            }
        }

        string? revitDirectory = Path.GetDirectoryName(revitFilePath);
        return Path.Combine(revitDirectory ?? revitFilePath, ExportFolderName);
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

    private static DirectoryInfo? FindAncestor(DirectoryInfo? directory, string name)
    {
        while (directory is not null)
        {
            if (directory.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return directory;
            }

            directory = directory.Parent;
        }

        return null;
    }
}
