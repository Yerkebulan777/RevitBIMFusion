using System.IO;

namespace CommonUtils.FileSystem;

public static class FileHelper
{
    /// <summary>
    /// Переносит файлы из временной папки в целевую по указанному паттерну.
    /// Перезаписывает файлы в целевой папке, если они уже существуют.
    /// </summary>
    public static void MoveFiles(string sourceDir, string destinationDir, string searchPattern = "*")
    {
        if (!Directory.Exists(sourceDir))
        {
            return;
        }

        _ = DirectoryLocator.EnsureCreated(destinationDir);

        foreach (string file in Directory.GetFiles(sourceDir, searchPattern))
        {
            string fileName = Path.GetFileName(file);
            string destination = Path.Combine(destinationDir, fileName);

            FileCleaner.DeleteExistsFile(destination);
            File.Move(file, destination);
        }
    }
}
