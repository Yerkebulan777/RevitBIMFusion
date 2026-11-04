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

    public static bool AreAllFresh(string sourcePath, string directory, string searchPattern, TimeSpan maxAge) =>
        Directory.Exists(directory) && AllFresh(sourcePath, new DirectoryInfo(directory).GetFiles(searchPattern), maxAge);

    /// <summary>Пишет маркер завершения со списком файлов набора — чтобы потом заметить удалённый или лишний файл. Вызывающий сначала очищает папку от старых файлов.</summary>
    public static void WriteManifest(string markerPath, string directory, string searchPattern)
    {
        // Через .tmp: лента и воркер могут читать маркер во время записи.
        string tempPath = markerPath + ".tmp";
        File.WriteAllLines(tempPath, SortedNames(new DirectoryInfo(directory).GetFiles(searchPattern)));
        FileCleaner.MoveOver(tempPath, markerPath);
    }

    /// <summary>Набор свежий, если маркер и все файлы новее источника и список файлов совпадает с записанным в маркере.</summary>
    public static bool IsFreshWithManifest(string sourcePath, string markerPath, string directory, string searchPattern, TimeSpan maxAge)
    {
        if (!IsFresh(sourcePath, markerPath, maxAge) || !Directory.Exists(directory))
        {
            return false;
        }

        // Один листинг на проверку: папка на сетевой шаре, время записи берётся из него же.
        FileInfo[] files = new DirectoryInfo(directory).GetFiles(searchPattern);
        return ManifestMatches(markerPath, files) && AllFresh(sourcePath, files, maxAge);
    }

    private static bool AllFresh(string sourcePath, FileInfo[] files, TimeSpan maxAge)
    {
        if (files.Length == 0 || !File.Exists(sourcePath))
        {
            return false;
        }

        DateTime sourceWrite = File.GetLastWriteTimeUtc(sourcePath);
        DateTime now = DateTime.UtcNow;
        return files.All(file => file.LastWriteTimeUtc > sourceWrite && now - file.LastWriteTimeUtc < maxAge);
    }

    // Маркер могут писать/держать параллельно (лента + воркер): это «не свежо», а не сбой задачи.
    private static bool ManifestMatches(string markerPath, FileInfo[] files)
    {
        try
        {
            return File.ReadAllLines(markerPath).SequenceEqual(SortedNames(files), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> SortedNames(IEnumerable<FileInfo> files) =>
        files.Select(file => file.Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
}
