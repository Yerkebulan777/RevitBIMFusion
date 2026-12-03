using CommonUtils.FileSystem;
using System.IO;

namespace RevitUtils.Helpers;

public static class LinkFileSearch
{
    private const string ProjectDirectoryName = "01_PROJECT";

    /// <summary>
    /// Finds up to two RVT candidates. An explicit model path takes precedence.
    /// Searches by name under the RVT folders of project sections and skips directories containing '#'.
    /// </summary>
    public static string[] Find(string? modelPath, string? modelName, IEnumerable<string?> anchorPaths)
    {
        if (modelPath is not null)
        {
            return PathValidator.IsValidFilePath(modelPath) && !IsIgnoredPath(new FileInfo(modelPath).Directory) && File.Exists(modelPath)
                ? [modelPath] : [];
        }

        if (modelName is not { Length: > 0 } || modelName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return [];
        }

        string fileName = modelName + ".rvt";
        var subfolders = new List<DirectoryInfo>();
        var modelFolders = anchorPaths.OfType<string>()
            .Where(Path.IsPathRooted)
            .Select(FindProjectDirectory)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(path => GetSearchableSubdirectories(new DirectoryInfo(path)))
            .SelectMany(GetSearchableSubdirectories)
            .Where(directory => directory.Name.Contains("RVT", StringComparison.OrdinalIgnoreCase));

        string[] nearby = FindMatches(modelFolders.SelectMany(EnumerateWorkingFolders));
        return nearby.Length > 0
            ? nearby
            : FindMatches(subfolders.SelectMany(GetSearchableSubdirectories).SelectMany(EnumerateTree));

        string[] FindMatches(IEnumerable<DirectoryInfo> directories) =>
            directories.Select(directory => Path.Combine(directory.FullName, fileName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(File.Exists)
                .Take(2)
                .ToArray();

        IEnumerable<DirectoryInfo> EnumerateWorkingFolders(DirectoryInfo directory)
        {
            yield return directory;
            foreach (DirectoryInfo child in GetSearchableSubdirectories(directory))
            {
                subfolders.Add(child);
                yield return child;
            }
        }
    }

    private static IEnumerable<DirectoryInfo> EnumerateTree(DirectoryInfo directory)
    {
        yield return directory;
        foreach (DirectoryInfo child in GetSearchableSubdirectories(directory))
        {
            foreach (DirectoryInfo descendant in EnumerateTree(child))
            {
                yield return descendant;
            }
        }
    }

    private static string? FindProjectDirectory(string path)
    {
        DirectoryInfo? project = DirectoryLocator.EnumerateSelfAndParents(new FileInfo(path).Directory)
            .FirstOrDefault(directory => directory.Name.Equals(ProjectDirectoryName, StringComparison.OrdinalIgnoreCase));
        return project is not null && !IsIgnoredPath(project) ? project.FullName : null;
    }

    private static bool IsIgnoredPath(DirectoryInfo? directory) =>
        DirectoryLocator.EnumerateSelfAndParents(directory).Any(IsIgnoredDirectory);

    private static IEnumerable<DirectoryInfo> GetSearchableSubdirectories(DirectoryInfo directory) =>
        DirectoryLocator.GetSubdirectories(directory).Where(child => !IsIgnoredDirectory(child));

    private static bool IsIgnoredDirectory(DirectoryInfo directory) => directory.Name.Contains("#", StringComparison.Ordinal);
}
