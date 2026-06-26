using Microsoft.Extensions.Logging;
using System.IO;

namespace CommonUtils.FileSystem;

public static class PathHelper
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
        // Ensure the target directory itself exists
        EnsureDirectory(targetDirectory);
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

    /// <summary>Маскирует пользовательскую часть пути для логов.</summary>
    public static string SanitizeForLog(string path)
    {
        try
        {
            string? directoryName = Path.GetDirectoryName(path);
            string fileName = Path.GetFileName(path);

            if (string.IsNullOrEmpty(directoryName))
            {
                return fileName;
            }

            // UNC paths ("\\server\share\...") have a leading empty element after
            // split, and the first two non-empty segments are server + share, which
            // must be preserved (they identify the actual resource). Mask only the
            // tail beyond share.
            bool isUnc = directoryName.StartsWith(@"\\", StringComparison.Ordinal) || directoryName.StartsWith("//", StringComparison.Ordinal);

            // Разбиваем на компоненты и берём последние 2
            // TakeLast() не доступен на .NET Framework 4.7/4.8, используем Skip
            string[] parts = directoryName.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            int skipCount = Math.Max(0, parts.Length - 2);
            List<string> tail = [.. parts.Skip(skipCount)];
            tail.Add(fileName);

            string joined = string.Join(Path.DirectorySeparatorChar.ToString(), tail);

            return isUnc
                ? @"\\" + @"..." + Path.DirectorySeparatorChar + joined
                : "..." + Path.DirectorySeparatorChar + joined;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>Создаёт директорию, если её нет.</summary>
    public static void EnsureDirectory(string path, ILogger? logger = null)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                if (Path.IsPathRooted(path))
                {
                    string directoryPath = path;

                    if (Path.HasExtension(path))
                    {
                        directoryPath = Path.GetDirectoryName(path);
                    }

                    if (!Directory.Exists(directoryPath))
                    {
                        DirectoryInfo dirInfo = Directory.CreateDirectory(directoryPath);
                        logger?.LogDebug("Directory created: '{Path}'", dirInfo.FullName);
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error creating directory '{Path}'", path);
            }
        }
    }

    /// <summary>Создаёт директорию, если её нет, и возвращает путь для цепочки вызовов.</summary>
    public static string EnsureCreated(string path)
    {
        if (!string.IsNullOrWhiteSpace(path) && !Directory.Exists(path))
        {
            _ = Directory.CreateDirectory(path);
        }

        return path;
    }

    /// <summary>Удаляет существующий файл.</summary>
    public static void DeleteExistsFile(string filePath, ILogger? logger = null)
    {
        if (File.Exists(filePath))
        {
            try
            {
                File.Delete(filePath);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error deleting file '{Path}'", filePath);
            }
        }
    }

    /// <summary>Очищает временные файлы. Пропускает null/пустые пути, не бросает исключения при неудаче.</summary>
    public static void CleanupFiles(IEnumerable<string?> paths, ILogger? logger = null)
    {
        foreach (string? path in paths.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to delete temp file: {Path}", path);
            }
        }
    }

    public static string GetSafeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Sheet";
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new(fileName.Where(c => !invalid.Contains(c)).ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "Sheet" : safe;
    }

    /// <summary>Санитизирует имя файла до ASCII. Для temp-файлов виртуального принтера:
    /// не-ASCII (например кириллица в номере листа «1и») может рассогласоваться между
    /// PrintToFileName и фактическим именем, которое записывает драйвер, после чего
    /// ожидаемый файл так и не появляется. Уникальность имён обеспечивает счётчик в вызывающем коде.</summary>
    public static string GetAsciiSafeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Sheet";
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new(fileName.Where(c => c < 128 && !invalid.Contains(c)).ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "Sheet" : safe;
    }

    /// <summary>Проверяет, является ли путь валидным путём файловой системы.</summary>
    public static bool IsValidFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            char[] invalidChars = Path.GetInvalidPathChars();
            if (path.IndexOfAny(invalidChars) >= 0)
            {
                return false;
            }

            string fileName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
            if (fileName.IndexOfAny(invalidFileNameChars) >= 0)
            {
                return false;
            }

            string baseName = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrEmpty(baseName))
            {
                return false;
            }

            string fullPath = Path.GetFullPath(path);
            return !string.IsNullOrEmpty(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException
                                    or PathTooLongException
                                    or NotSupportedException
                                    or IOException)
        {
            return false;
        }
    }
}
