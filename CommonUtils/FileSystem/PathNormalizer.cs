namespace CommonUtils.FileSystem;

public static class PathNormalizer
{
    /// <summary>Маскирует путь для логов: оставляет две последние папки и имя файла.</summary>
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

            bool isUnc = directoryName.StartsWith(@"\\", StringComparison.Ordinal) || directoryName.StartsWith("//", StringComparison.Ordinal);

            string[] parts = directoryName.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            List<string> tail = [.. parts.Skip(Math.Max(0, parts.Length - 2)), fileName];
            string joined = string.Join(Path.DirectorySeparatorChar.ToString(), tail);

            return (isUnc ? @"\..." : "...") + Path.DirectorySeparatorChar + joined;
        }
        catch
        {
            return string.Empty;
        }
    }
}
