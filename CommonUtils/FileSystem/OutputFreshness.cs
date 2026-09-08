namespace CommonUtils.FileSystem;

/// <summary>Актуальность существующего выхода относительно исходного файла.</summary>
public static class OutputFreshness
{
    public static bool IsFresh(string sourcePath, string outputPath, TimeSpan maxAge)
    {
        if (!File.Exists(sourcePath) || !File.Exists(outputPath))
        {
            return false;
        }

        DateTime outputWrite = File.GetLastWriteTimeUtc(outputPath);
        return outputWrite > File.GetLastWriteTimeUtc(sourcePath)
            && DateTime.UtcNow - outputWrite < maxAge;
    }

    public static bool AreAllFresh(string sourcePath, string directory, string searchPattern, TimeSpan maxAge)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        string[] files = Directory.GetFiles(directory, searchPattern);
        return files.Length > 0 && Array.TrueForAll(files, file => IsFresh(sourcePath, file, maxAge));
    }
}
