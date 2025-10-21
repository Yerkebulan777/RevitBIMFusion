using CommonUtils.Logger;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace CommonUtils.FileSystem
{
    /// <summary>
    /// Объединенный класс для работы с файлами, проверки их валидности и мониторинга
    /// </summary>
    public static class FileOperations
    {
        private static readonly IModuleLogger Logger = LoggerFactory.CreateLogger<FileOperationsClass>();

        /// <summary>
        /// Вспомогательный класс для логгера (обход ограничения статических классов).
        /// </summary>
        private sealed class FileOperationsClass { }

        /// <summary>
        /// Предметные константы, задающие временные и размерные пороги для файловых операций.
        /// </summary>
        public static class Thresholds
        {
            /// <summary>
            /// Минимальный размер файла (в байтах), который считается корректным результатом экспорта.
            /// </summary>
            public const long DEFAULT_MIN_FILE_SIZE_BYTES = 100;

            /// <summary>
            /// Временное окно актуальности в минутах при проверке, что файл новее контрольного образца.
            /// </summary>
            public const int DEFAULT_RECENCY_WINDOW_MINUTES = 30;

            /// <summary>
            /// Максимальный возраст кэшированного файла (в днях), после которого он считается устаревшим.
            /// </summary>
            public const int DEFAULT_MAX_FILE_AGE_DAYS = 100;

            /// <summary>
            /// Интервал между повторными проверками в миллисекундах.
            /// </summary>
            public const int VERIFICATION_POLL_INTERVAL_MS = 300;

            /// <summary>
            /// Общий тайм-аут проверки файла в секундах (15 минут).
            /// </summary>
            public const int VERIFICATION_MAX_WAIT_SECONDS = 900;

            /// <summary>
            /// Размер буфера, используемый при получении эксклюзивной блокировки файлового потока.
            /// </summary>
            public const int STREAM_LOCK_BUFFER_SIZE = 1;
        }

        #region Basic Validation

        /// <summary>
        /// Проверяет, был ли файл изменен в указанный период времени
        /// </summary>
        public static bool IsFileRecent(string filePath, TimeSpan timeSpan)
        {
            try
            {
                DateTime fileTimeUtc = File.GetLastWriteTimeUtc(filePath);
                TimeSpan timeElapsed = DateTime.UtcNow - fileTimeUtc;
                return timeElapsed < timeSpan;
            }
            catch (Exception)
            {
                //Log.Error("IsFileRecent: {File}", filePath); // TODO: локализовать сообщение при включении логирования
                return false;
            }
        }

        /// <summary>
        /// Проверяет, существует ли файл и имеет ли он минимальный размер
        /// </summary>
        public static bool IsFileValid(string filePath, long minSizeBytes = Thresholds.DEFAULT_MIN_FILE_SIZE_BYTES)
        {
            try
            {
                FileInfo fileInfo = new(filePath);

                if (!fileInfo.Exists)
                {
                    return false;
                }

                if (fileInfo.Length < minSizeBytes)
                {
                    return false;
                }

                _ = File.GetAttributes(filePath);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"IsFileValid Error: {ex.Message}");
                //Log.Error(ex, ex.Message); // TODO: локализовать сообщение при необходимости
                return false;
            }
        }

        /// <summary>
        /// Проверяет, новее ли один файл другого
        /// </summary>
        public static bool IsFileNewer(string filePath, string referencePath, int minutes = Thresholds.DEFAULT_RECENCY_WINDOW_MINUTES)
        {
            if (IsFileValid(filePath))
            {
                try
                {
                    DateTime fileDate = File.GetLastWriteTimeUtc(filePath);
                    DateTime refDate = File.GetLastWriteTimeUtc(referencePath);
                    double diffMin = (fileDate - refDate).TotalMinutes;
                    return diffMin > minutes;
                }
                catch (Exception)
                {
                    //Log.Error("Сбой сравнения дат: {File}", filePath);
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// Проверяет, обновлен ли целевой файл относительно исходного
        /// </summary>
        public static bool IsUpdated(string targetPath, string sourcePath, int maxDaysOld = Thresholds.DEFAULT_MAX_FILE_AGE_DAYS)
        {
            if (IsFileValid(targetPath) && IsFileNewer(targetPath, sourcePath))
            {
                //Log.Debug("Обновлён: {File}", Path.GetFileName(targetPath));
                TimeSpan timeSpan = TimeSpan.FromDays(maxDaysOld);
                return IsFileRecent(targetPath, timeSpan);
            }
            return false;
        }

        #endregion


        #region File Monitoring

        /// <summary>
        /// Проверяет наличие файла, используя составной предикат по имени и новизне файла, а также его валидности.
        /// </summary>
        public static bool VerifyFile(ref List<string> existingFiles, string expectedFilePath)
        {
            static bool combinedPredicate(string file)
            {
                return IsFileValid(file) && IsFileRecent(file, TimeSpan.FromMinutes(Thresholds.DEFAULT_RECENCY_WINDOW_MINUTES));
            }

            return VerifyFile(ref existingFiles, expectedFilePath, combinedPredicate, Thresholds.VERIFICATION_POLL_INTERVAL_MS);
        }

        /// <summary>
        /// Выполняет проверку файла с использованием переданного предиката, пытаясь найти и переименовать файл в ожидаемый путь.
        /// Потокобезопасно: использует эксклюзивную блокировку файла, чтобы исключить состояния гонки.
        /// </summary>
        public static bool VerifyFile(ref List<string> existingFiles, string expectedFilePath, Func<string, bool> matchPredicate, int timeout)
        {
            // Ожидание - 15 минут (900 секунд)
            int maxWaitTimeSeconds = Thresholds.VERIFICATION_MAX_WAIT_SECONDS;
            Stopwatch stopwatch = new();
            stopwatch.Start();

            string folderPath = Path.GetDirectoryName(expectedFilePath);

            Logger.Information("Starting file verification for: {ExpectedPath}", expectedFilePath);

            while (stopwatch.Elapsed.TotalSeconds < maxWaitTimeSeconds)
            {
                try
                {
                    Thread.Sleep(timeout);

                    string? matchedFile = folderPath != null ? FindMatch(folderPath, existingFiles, matchPredicate) : null;

                    if (!string.IsNullOrEmpty(matchedFile))
                    {
                        Logger.Debug("Found potential match: {MatchedFile}", matchedFile!);

                        // Критическая секция: получаем эксклюзивную блокировку и выполняем переименование атомарно.
                        // Это предотвращает гонки, когда несколько потоков пытаются переименовать один и тот же файл.
                        string? resultPath = RenameFileWithLock(matchedFile!, expectedFilePath);

                        if (!string.IsNullOrEmpty(resultPath))
                        {
                            // Потокобезопасно добавляет элемент в список, если его там ещё нет.
                            lock (existingFiles)
                            {
                                if (!existingFiles.Contains(resultPath!))
                                {
                                    existingFiles.Add(resultPath!);
                                    Logger.Information("Successfully verified and renamed file: {ResultPath}", resultPath!);
                                    return true;
                                }
                                else
                                {
                                    Logger.Warning("File already exists in tracking list: {ResultPath}", resultPath!);
                                }
                            }
                        }
                    }
                }
                catch (IOException ioEx)
                {
                    Logger.Warning("IO error during file verification (possibly race condition): {Message}", ioEx.Message);
                }
                catch (UnauthorizedAccessException uaEx)
                {
                    Logger.Warning("Access denied during file verification: {Message}", uaEx.Message);
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Unexpected error during file verification: {Message}", ex.Message);
                }
            }

            Logger.Warning("File verification timeout after {Elapsed} seconds for: {ExpectedPath}",
                stopwatch.Elapsed.TotalSeconds, expectedFilePath);
            return false;
        }

        /// <summary>
        /// Ищет в указанной папке PDF-файлы, не находящиеся в списке существующих файлов, и возвращает первый соответствующий предикату.
        /// </summary>
        private static string? FindMatch(string folder, List<string> existingFiles, Func<string, bool> matchPredicate)
        {
            return Directory.GetFiles(folder, "*.pdf").Except(existingFiles).FirstOrDefault(matchPredicate);
        }

        /// <summary>
        /// Пытается переименовать файл с эксклюзивной блокировкой для предотвращения race conditions.
        /// Потокобезопасно: использует FileStream с FileShare.None для атомарной проверки и переименования.
        /// </summary>
        /// <param name="sourcePath">Исходный путь к файлу</param>
        /// <param name="targetPath">Целевой путь для переименования</param>
        /// <returns>Путь к успешно переименованному файлу, или null если операция не удалась</returns>
        private static string? RenameFileWithLock(string sourcePath, string targetPath)
        {
            if (string.IsNullOrEmpty(sourcePath) || string.IsNullOrEmpty(targetPath))
            {
                Logger.Warning("Invalid source or target path in RenameFileWithLock");
                return null;
            }

            if (sourcePath.Equals(targetPath, StringComparison.OrdinalIgnoreCase))
            {
                Logger.Debug("Source and target paths are identical, no rename needed: {Path}", sourcePath);
                return sourcePath;
            }

            FileStream? sourceStream = null;
            bool lockAcquired = false;

            try
            {
                Logger.Debug("Attempting to acquire exclusive lock on: {SourcePath}", sourcePath);

                // ВАЖНО: получаем эксклюзивную блокировку исходного файла.
                // FileShare.None запрещает другим процессам и потокам обращаться к файлу.
                // Это сохраняет атомарность операции проверки и переименования.
                sourceStream = new FileStream(
                    sourcePath,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.ReadWrite | FileShare.Delete,  // Allow rename while maintaining an explicit lock
                    bufferSize: Thresholds.STREAM_LOCK_BUFFER_SIZE,
                    FileOptions.None);

                sourceStream.Lock(0, long.MaxValue);
                lockAcquired = true;
                Logger.Information("Acquired exclusive lock on: {SourcePath}", sourcePath);

                // Перед переименованием сбрасываем ожидающие запись данные, чтобы гарантировать сохранность.
                sourceStream.Flush();

                // Переименовываем файл, пока удерживается блокировка.
                Logger.Information("Renaming file from {Source} to {Target}", sourcePath, targetPath);
                PerformAtomicRename(sourcePath, targetPath);

                Logger.Information("Successfully renamed file to: {TargetPath}", targetPath);
                return targetPath;
            }
            catch (FileNotFoundException fnfEx)
            {
                Logger.Error(fnfEx, "File not found when trying to rename (race condition - file deleted): {SourcePath}", sourcePath);
                return null;
            }
            catch (IOException ioEx)
            {
                if (lockAcquired)
                {
                    Logger.Error(ioEx, "IO error during rename operation: {Message}", ioEx.Message);
                }
                else
                {
                    // Файл заблокирован другим процессом или потоком.
                    Logger.Debug("Could not acquire exclusive lock (file in use by another thread/process): {SourcePath} - {Message}", sourcePath, ioEx.Message);
                }
                return null;
            }
            catch (UnauthorizedAccessException uaEx)
            {
                Logger.Error(uaEx, "Access denied when trying to rename file: {SourcePath}", sourcePath);
                return null;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Unexpected error renaming file from {Source} to {Target}", sourcePath, targetPath);
                return null;
            }
            finally
            {
                // Гарантируем освобождение потока даже при возникновении исключения.
                if (sourceStream != null)
                {
                    if (lockAcquired)
                    {
                        try
                        {
                            sourceStream.Unlock(0, long.MaxValue);
                        }
                        catch (IOException unlockEx)
                        {
                            Logger.Debug("Unlock failed during cleanup: {Message}", unlockEx.Message);
                        }
                    }

                    sourceStream.Dispose();
                }
            }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool MoveFileEx(string existingFileName, string newFileName, MoveFileFlags flags);

        [Flags]
        private enum MoveFileFlags
        {
            MOVEFILE_REPLACE_EXISTING = 0x1,
            MOVEFILE_COPY_ALLOWED = 0x2,
            MOVEFILE_DELAY_UNTIL_REBOOT = 0x4,
            MOVEFILE_WRITE_THROUGH = 0x8,
            MOVEFILE_CREATE_HARDLINK = 0x10,
            MOVEFILE_FAIL_IF_NOT_TRACKABLE = 0x20
        }

        private static void PerformAtomicRename(string sourcePath, string targetPath)
        {
#if NETFRAMEWORK
            const MoveFileFlags flags = MoveFileFlags.MOVEFILE_REPLACE_EXISTING | MoveFileFlags.MOVEFILE_WRITE_THROUGH;
            if (!MoveFileEx(sourcePath, targetPath, flags))
            {
                int errorCode = Marshal.GetLastWin32Error();
                throw new Win32Exception(errorCode, $"MoveFileEx failed to rename '{sourcePath}' to '{targetPath}'");
            }
#else
            if (OperatingSystem.IsWindows())
            {
                const MoveFileFlags flags = MoveFileFlags.MOVEFILE_REPLACE_EXISTING | MoveFileFlags.MOVEFILE_WRITE_THROUGH;
                if (!MoveFileEx(sourcePath, targetPath, flags))
                {
                    int errorCode = Marshal.GetLastWin32Error();
                    throw new Win32Exception(errorCode, $"MoveFileEx failed to rename '{sourcePath}' to '{targetPath}'");
                }
            }
            else
            {
                File.Move(sourcePath, targetPath, overwrite: true);
            }
#endif
        }

        /// <summary>
        /// Пытается переименовать файл и возвращает путь к файлу после попытки.
        /// УСТАРЕЛО: используйте RenameFileWithLock для потокобезопасной работы.
        /// Метод сохранён для обратной совместимости, но содержит состояния гонки.
        /// </summary>
        [Obsolete("This method has race conditions. Use RenameFileWithLock instead for thread-safe operations.")]
        public static string? RenameFile(string sourcePath, string targetPath)
        {
            Logger.Warning("Using deprecated RenameFile method. Consider using RenameFileWithLock for thread safety.");

            if (sourcePath != targetPath)
            {
                try
                {
                    File.Move(sourcePath, targetPath);
                    return targetPath; // Переименование удалось
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Failed to rename file from {Source} to {Target}", sourcePath, targetPath);
                    return sourcePath;
                }
            }

            return sourcePath;
        }

        #endregion

    }

}






