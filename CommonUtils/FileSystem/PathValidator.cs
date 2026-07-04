namespace CommonUtils.FileSystem;

public static class PathValidator
{
    /// <summary>Проверяет, является ли путь валидным путём файловой системы.</summary>
    public static bool IsValidFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string fileName = Path.GetFileName(path);
            string fullPath = Path.GetFullPath(path);
            string baseName = Path.GetFileName(path);

            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return false;
            }
            else if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return false;
            }
            else if (string.IsNullOrWhiteSpace(baseName))
            {
                return false;
            }
            else if (string.IsNullOrEmpty(fullPath))
            {
                return false;
            }

            return  Path.IsPathRooted(fullPath);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
