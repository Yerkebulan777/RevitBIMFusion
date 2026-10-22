namespace CommonUtils.FileSystem;

public static class PathValidator
{
    public static bool IsValidFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        try
        {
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
