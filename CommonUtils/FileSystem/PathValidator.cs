namespace CommonUtils.FileSystem;

public static class PathValidator
{
    /// <summary>Проверяет, является ли путь валидным путём файловой системы.</summary>
    public static bool IsValidFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        try
        {
            // GetFullPath бросает на неразрешимом пути; его результат всегда рутирован.
            _ = Path.GetFullPath(path);
            string fileName = Path.GetFileName(path);
            return !string.IsNullOrWhiteSpace(fileName) && fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
