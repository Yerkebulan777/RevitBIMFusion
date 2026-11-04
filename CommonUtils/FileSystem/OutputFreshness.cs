namespace CommonUtils.FileSystem;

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
        return files.Length > 0 && files.All(file => IsFresh(sourcePath, file, maxAge));
    }

    /// <summary>Пишет маркер завершения со списком файлов набора — чтобы потом заметить удалённый или лишний файл. Вызывающий сначала очищает папку от старых файлов.</summary>
    public static void WriteManifest(string markerPath, string directory, string searchPattern) =>
        File.WriteAllLines(markerPath, ListNames(directory, searchPattern));

    /// <summary>Набор свежий, если маркер и все файлы новее источника и список файлов совпадает с записанным в маркере.</summary>
    public static bool IsFreshWithManifest(string sourcePath, string markerPath, string directory, string searchPattern, TimeSpan maxAge) =>
        IsFresh(sourcePath, markerPath, maxAge)
        && AreAllFresh(sourcePath, directory, searchPattern, maxAge)
        && ManifestMatches(markerPath, directory, searchPattern);

    // Маркер могут писать/держать параллельно (лента + воркер): это «не свежо», а не сбой задачи.
    private static bool ManifestMatches(string markerPath, string directory, string searchPattern)
    {
        try
        {
            return File.ReadAllLines(markerPath).SequenceEqual(ListNames(directory, searchPattern), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> ListNames(string directory, string searchPattern) =>
        Directory.GetFiles(directory, searchPattern)
            .Select(file => Path.GetFileName(file))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
}
