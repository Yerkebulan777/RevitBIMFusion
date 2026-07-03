using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.IO;

namespace CommonUtils.FileSystem;

/// <summary>
/// Очистка папок экспорта от старых дублей: удаление + архивация.
/// Политика разделена на не старые (≤ 100 дней) и старые (> 100 дней) файлы.
/// Защита от частого запуска — реестр HKCU\SOFTWARE\RevitBIMFusion\Cleanup.
/// </summary>
public static class ExportFolderCleaner
{
    private const string RegistryPath = @"SOFTWARE\RevitBIMFusion\Cleanup";
    private const string RegistryValueName = "LastCleanupDate";
    private static readonly TimeSpan OldFileThreshold = TimeSpan.FromDays(100);
    private const long ArchiveSizeThreshold = 30L * 1024 * 1024; // 30 MB
    private const int KeepLastCount = 3;
    private const string ArchiveFolderName = "#_АРХИВ";

    /// <summary>
    /// Подпапки экспорта с маппингом на расширение файлов для очистки.
    /// 05_NWC, 06_DATA исключены — не чистим.
    /// </summary>
    private static readonly Dictionary<string, string> ExportFolderMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["03_PDF"] = ".pdf",
        ["02_DWG"] = ".dwg",
        // 05_NWC, 06_DATA — исключены, не чистим
    };

    /// <summary>
    /// Выполняет очистку всех подпапок экспорта по расписанной политике.
    /// Безопасен для повторных вызовов — проверяет реестр (один раз в день).
    /// </summary>
    /// <param name="baseExportDir">Корневая директория экспорта (родитель 03_PDF/, 02_DWG/ и т.д.).</param>
    /// <param name="logger">Логгер.</param>
    public static void CleanupExportDirs(string baseExportDir, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(baseExportDir) || !Directory.Exists(baseExportDir))
        {
            return;
        }

        // 1. Защита от нагрузки: реестр — один cleanup в день
        if (IsCleanupDoneToday())
        {
            logger.LogDebug("Export folder cleanup already done today, skipping");
            return;
        }

        DateTime cutoffDate = DateTime.UtcNow - OldFileThreshold;

        // 2. Обход каждой подпапки экспорта с фильтром по формату
        foreach (var entry in ExportFolderMap)
        {
            string subfolder = entry.Key;
            string extension = entry.Value;
            string dir = Path.Combine(baseExportDir, subfolder);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            CleanupSingleFolder(dir, extension, baseExportDir, cutoffDate, logger);
        }

        // 3. Запись в реестр — сегодня чистили
        MarkCleanupDoneToday();
        logger.LogInformation("Export folder cleanup completed");
    }

    private static bool IsCleanupDoneToday()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            string? lastDate = key?.GetValue(RegistryValueName) as string;
            return string.Equals(lastDate, DateTime.UtcNow.ToString("yyyy-MM-dd"), StringComparison.Ordinal);
        }
        catch
        {
            return false; // ошибка чтения → выполняем cleanup
        }
    }

    private static void MarkCleanupDoneToday()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryPath)
                ?? throw new InvalidOperationException($"Cannot create registry key: {RegistryPath}");
            key.SetValue(RegistryValueName, DateTime.UtcNow.ToString("yyyy-MM-dd"), RegistryValueKind.String);
        }
        catch
        {
            // Сбой записи не должен ломать экспорт — лог и игнор.
            // BimMelLogger может быть недоступен на уровне статики, поэтому не логируем.
        }
    }

    /// <summary>
    /// Обрабатывает одну подпапку экспорта: посторонние файлы удаляет,
    /// профильные группирует по имени и применяет политику old/non-old.
    /// </summary>
    private static void CleanupSingleFolder(string folderPath, string expectedExtension, string baseExportDir, DateTime cutoffDate, ILogger logger)
    {
        FileInfo[] allFiles;
        try
        {
            allFiles = new DirectoryInfo(folderPath).GetFiles("*", SearchOption.AllDirectories);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Cannot access export subfolder: {Path}", folderPath);
            return;
        }

        if (allFiles.Length == 0)
        {
            return;
        }

        // Разделяем на профильные (соответствуют формату папки) и посторонние
        var formatFiles = new List<FileInfo>();
        foreach (FileInfo file in allFiles)
        {
            if (file.Extension.Equals(expectedExtension, StringComparison.OrdinalIgnoreCase))
            {
                formatFiles.Add(file);
            }
            else
            {
                SafeDelete(file, logger);
            }
        }

        if (formatFiles.Count == 0)
        {
            return;
        }

        // Профильные: группировка по имени и полная политика
        var groups = formatFiles.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var sorted = group.OrderByDescending(f => f.LastWriteTimeUtc).ToList();

            // Определяем, есть ли среди файлов не старые (≤ 100 дней)
            FileInfo newest = sorted[0];
            bool newestIsNonOld = newest.LastWriteTimeUtc >= cutoffDate;

            // Не старые: политика для файлов ≤ 100 дней
            if (newestIsNonOld)
            {
                MoveToArchive(newest, baseExportDir, logger);

                // Остальные дубли среди не старых → удалить
                foreach (FileInfo file in sorted.Skip(1))
                {
                    if (file.LastWriteTimeUtc >= cutoffDate)
                    {
                        SafeDelete(file, logger);
                    }
                }
            }

            // Старые: политика для файлов > 100 дней
            var oldFiles = sorted.Where(f => f.LastWriteTimeUtc < cutoffDate).ToList();
            if (oldFiles.Count >= 2)
            {
                oldFiles = oldFiles.OrderByDescending(f => f.LastWriteTimeUtc).ToList();

                // Keep last 3 — оставляем
                var candidates = oldFiles.Skip(KeepLastCount).ToList();

                foreach (FileInfo file in candidates)
                {
                    if (file.Length < ArchiveSizeThreshold)
                    {
                        SafeDelete(file, logger);
                    }
                    else
                    {
                        MoveToArchive(file, baseExportDir, logger);
                    }
                }
            }
            // oldFiles.Count == 1: уникальный старый файл → не трогаем
        }
    }

    /// <summary>
    /// Перемещает файл в #_АРХИВ/{yyyy-MM-dd}/.
    /// </summary>
    private static void MoveToArchive(FileInfo file, string baseExportDir, ILogger logger)
    {
        try
        {
            string archiveDir = Path.Combine(baseExportDir, ArchiveFolderName,
                file.LastWriteTimeUtc.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(archiveDir);

            string destPath = Path.Combine(archiveDir, file.Name);

            // Delete + Move вместо Move(overwrite:true) — нет на net47/48
            if (File.Exists(destPath))
            {
                File.Delete(destPath);
            }
            File.Move(file.FullName, destPath);

            logger.LogInformation("Archived: {File} → {Dest}", file.Name,
                PathNormalizer.SanitizeForLog(destPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Failed to archive file: {Path}", file.FullName);
        }
    }

    /// <summary>
    /// Удаляет файл. Сбой логируется как warning, исключение не пробрасывается.
    /// </summary>
    private static void SafeDelete(FileInfo file, ILogger logger)
    {
        try
        {
            file.Delete();
            logger.LogInformation("Deleted duplicate: {File} ({Size} bytes, modified {Modified})",
                file.Name, file.Length, file.LastWriteTimeUtc.ToString("yyyy-MM-dd"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Failed to delete file: {Path}", file.FullName);
        }
    }
}
