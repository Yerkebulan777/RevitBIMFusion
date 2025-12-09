using Autodesk.Revit.DB;
using System.Diagnostics;

namespace ResaveGuard
{
    /// <summary>
    /// Оптимизированные вспомогательные методы для операций с файлами Revit
    /// </summary>
    public static class OptimizedRevitFileHelper
    {
        private const int MAX_STRING_LENGTH = 500;      // Ограничение длины строк для сравнения
        private const double EARLY_EXIT_THRESHOLD = 0.95; // Порог для раннего выхода

        /// <summary>
        /// Находит путь к связанному файлу через нечеткое сравнение имен
        /// </summary>
        public static string? FindLinkedFilePath(string projectPath, string linkName, double tolerance = 0.7, Action<string>? outputCallback = null)
        {
            outputCallback?.Invoke($"\nStarting link search: {linkName}");

            string searchSuffix = ExtractSuffix(linkName);
            if (searchSuffix.Length > MAX_STRING_LENGTH)
            {
                searchSuffix = searchSuffix.Substring(0, MAX_STRING_LENGTH);
            }

            if (string.IsNullOrEmpty(searchSuffix))
            {
                outputCallback?.Invoke("Cannot extract suffix from link name");
                return null;
            }

            if (!Directory.Exists(projectPath))
            {
                outputCallback?.Invoke($"Project path does not exist: {projectPath}");
                return null;
            }

            string? bestMatch = null;
            double bestTolerance = tolerance;
            int filesChecked = 0;

            string[] directories = Directory.GetDirectories(projectPath);

            foreach (string dir in directories)
            {
                string dirName = Path.GetFileName(dir);
                if (dirName.Contains("#"))
                {
                    continue;
                }

                string rvtDir = Path.Combine(dir, "01_RVT");
                if (!Directory.Exists(rvtDir))
                {
                    continue;
                }

                string[] rvtFiles = Directory.GetFiles(rvtDir, "*.rvt", SearchOption.TopDirectoryOnly);

                foreach (string filePath in rvtFiles)
                {
                    filesChecked++;

                    string fileName = Path.GetFileNameWithoutExtension(filePath);
                    string fileSuffix = ExtractSuffix(fileName);
                    
                    if (fileSuffix.Length > MAX_STRING_LENGTH)
                    {
                        fileSuffix = fileSuffix.Substring(0, MAX_STRING_LENGTH);
                    }

                    if (string.IsNullOrEmpty(fileSuffix))
                    {
                        continue;
                    }

                    double matchValue = StringSimilarityHelper.CalculateSimilarity(searchSuffix, fileSuffix);

                    if (matchValue > bestTolerance)
                    {
                        bestTolerance = matchValue;
                        bestMatch = filePath;

                        // Ранний выход при отличном совпадении
                        if (matchValue > EARLY_EXIT_THRESHOLD)
                        {
                            outputCallback?.Invoke($"Early exit: excellent match found (similarity={matchValue:F3}) after {filesChecked} files");
                            outputCallback?.Invoke($"Best match: {bestMatch}");
                            return bestMatch;
                        }
                    }
                }
            }

            outputCallback?.Invoke($"Search completed: {filesChecked} files checked, best similarity={bestTolerance:F3}");
            if (bestMatch != null)
            {
                outputCallback?.Invoke($"Best match: {bestMatch}");
            }

            return bestMatch;
        }

        /// <summary>
        /// Пересохраняет документ Revit как новый центральный файл
        /// </summary>
        public static string ReSaveRevitFile(Document doc, string directory, string filePath, Action<string>? outputCallback = null)
        {
            if (doc == null)
            {
                return "Document is null";
            }

            string fileName = Path.GetFileNameWithoutExtension(filePath);

            if (!doc.IsWorkshared)
            {
                return "Document is not workshared";
            }

            if (!Directory.Exists(directory))
            {
                return $"Directory does not exist: {directory}";
            }

            try
            {
                outputCallback?.Invoke($"Start saved file: {fileName}");

                string saveFilePath = Path.Combine(directory, fileName + ".rvt");

                // Проверка блокировки файла
                if (File.Exists(saveFilePath))
                {
                    if (IsFileLocked(saveFilePath))
                    {
                        string lockedMessage = $"ERROR: File is locked by another process: {saveFilePath}";
                        outputCallback?.Invoke(lockedMessage);
                        return lockedMessage;
                    }
                }

                // Проверка прав на запись
                if (!HasWritePermission(directory))
                {
                    string permissionMessage = $"ERROR: No write permission for directory: {directory}";
                    outputCallback?.Invoke(permissionMessage);
                    return permissionMessage;
                }

                ModelPath saveModelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(saveFilePath);

                SaveAsOptions saveOptions = new()
                {
                    OverwriteExistingFile = true
                };

                WorksharingSaveAsOptions worksharingOptions = new()
                {
                    SaveAsCentral = true,
                    OpenWorksetsDefault = SimpleWorksetConfiguration.AskUserToSpecify
                };
                saveOptions.SetWorksharingOptions(worksharingOptions);

                doc.SaveAs(saveModelPath, saveOptions);

                RelinquishOptions relinquishOptions = new(true)
                {
                    CheckedOutElements = true,
                    FamilyWorksets = true,
                    StandardWorksets = true,
                    UserWorksets = true,
                    ViewWorksets = true
                };

                TransactOptions transactOptions = new();
                doc.RelinquishOwnership(relinquishOptions, transactOptions);

                _ = Process.Start(directory);

                return $"File successfully saved: {fileName}";
            }
            catch (Exception ex)
            {
                string message = $"EXCEPTION: {ex.Message}";
                outputCallback?.Invoke(message);
                return message;
            }
        }

        /// <summary>
        /// Проверяет заблокирован ли файл другим процессом
        /// </summary>
        private static bool IsFileLocked(string filePath)
        {
            try
            {
                using FileStream stream = new(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                stream.Close();
                return false;
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>
        /// Проверяет наличие прав на запись в директорию
        /// </summary>
        private static bool HasWritePermission(string directory)
        {
            try
            {
                string testFile = Path.Combine(directory, $"_write_test_{Guid.NewGuid()}.tmp");
                using FileStream fs = File.Create(testFile, 1, FileOptions.DeleteOnClose);
                fs.WriteByte(0);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        /// <summary>
        /// Извлекает суффикс из строки начиная с "_" после 35% длины
        /// </summary>
        private static string ExtractSuffix(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            int startPosition = (int)(text.Length * 0.35);
            int underscoreIndex = text.IndexOf('_', startPosition);

            return underscoreIndex == -1 || underscoreIndex >= text.Length - 1 ? text : text.Substring(underscoreIndex);
        }
    }
}
