using Microsoft.Extensions.Logging;
using System.IO;
using System.Linq;

namespace CommonUtils.FileSystem;

public static class PathHelper
{
    // ponytail: Distinct() removes the duplicate "APT" at indices 2 and 13.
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

    /// <summary>Возвращает имя раздела (AR, AS, KJ и т.д.) по пути к файлу.</summary>
    public static string GetSectionName(string filePath)
    {
        foreach (string section in _sectionAcronyms)
        {
            string? foundPath = TryFindDirectoryByPattern(filePath, section);

            if (foundPath is not null)
            {
                return section;
            }
        }

        throw new InvalidOperationException($"Section not found for file: {filePath}");
    }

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
    public static string SanitizeForLog(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path ?? string.Empty;
        }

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
            return path ?? string.Empty;
        }
    }

    /// <summary>Возвращает UNC-путь для сетевого ресурса.</summary>
    public static string GetUNCPath(string inputPath)
    {
        inputPath = Path.GetFullPath(inputPath);

#if NETFRAMEWORK
        // Registry.CurrentUser and OpenSubKey are available only on Windows.
        // Guard the entire block so the method remains callable on cross-platform
        // tests (where Microsoft.Win32.Registry throws PlatformNotSupportedException).
        if (string.IsNullOrEmpty(inputPath))
        {
            return inputPath;
        }

        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Network\\" + inputPath[0]);
            if (key?.GetValue("RemotePath") is string remotePath && !string.IsNullOrEmpty(remotePath))
            {
                inputPath = remotePath + inputPath.Substring(2);
            }
        }
        catch (Exception)
        {
            // Registry access can fail in locked-down environments (services, CI,
            // sandboxed processes). Fall through with the original path.
        }
#endif
        return inputPath;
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
                        directoryPath = Path.GetDirectoryName(path) ?? path;
                    }

                    if (!Directory.Exists(directoryPath))
                    {
                        _ = Directory.CreateDirectory(directoryPath);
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

    /// <summary>Обеспечивает уникальность пути, добавляя суффикс (1), (2)…</summary>
    public static string EnsureUniquePath(string path, int max = 3)
    {
        if (File.Exists(path))
        {
            int counter = 1;
            string ext = Path.GetExtension(path);
            string dir = Path.GetDirectoryName(path) ?? string.Empty;
            string name = Path.GetFileNameWithoutExtension(path);

            while (true)
            {
                string candidate = Path.Combine(dir, $"{name}({counter}){ext}");

                if (!File.Exists(candidate))
                {
                    return candidate;
                }

                counter++;

                if (counter > max)
                {
                    // Cleanup previous candidates and the original file, then keep original name
                    for (int i = 1; i < counter; i++)
                    {
                        string oldCandidate = Path.Combine(dir, $"{name}({i}){ext}");
                        DeleteExistsFile(oldCandidate);
                    }

                    DeleteExistsFile(path);
                    return path;
                }
            }
        }

        return path;
    }

    /// <summary>Перемещает все файлы из одной директории в другую.</summary>
    public static void MoveAllFiles(string source, string destination)
    {
        EnsureDirectory(destination);
        DirectoryInfo directory = new(source);

        foreach (FileInfo info in directory.EnumerateFiles())
        {
            string targetPath = Path.Combine(destination, info.Name);
            // Remove existing target before move to avoid IOException
            DeleteExistsFile(targetPath);
            File.Move(info.FullName, targetPath);
        }
    }

    /// <summary>Ожидает появления файла в течение указанного времени (секунды).</summary>
    public static bool AwaitExistsFile(string filePath, int duration = 300)
    {
        int counter = 0;

        // ВНИМАНИЕ: Thread.Sleep блокирует UI-поток Revit. Этот метод вызывается
        // только из фоновых I/O операций, не из Revit API команд.
        while (counter < duration)
        {
            counter++;

            Thread.Sleep(1000);

            if (File.Exists(filePath))
            {
                return true;
            }
        }

        return false;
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

    /// <summary>Оценивает суммарный размер файлов в директории (в байтах).</summary>
    public static long EstimateDirectorySize(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            return 0;
        }

        try
        {
            return Directory.EnumerateFiles(directoryPath, "*", SearchOption.AllDirectories)
                .Sum(file => new FileInfo(file).Length);
        }
        catch
        {
            return 0;
        }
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
