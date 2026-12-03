using CommonUtils.FileSystem;
using System.IO;

namespace RevitUtils.Helpers;

public static class LinkFileSearch
{
    private const int ProjectSearchDepth = 4;

    /// <summary>
    /// Finds up to two RVT candidates to distinguish a unique match from an ambiguous model name.
    /// An explicit model path takes precedence over the file name and project search paths.
    /// </summary>
    public static string[] Find(string? modelPath, string? modelName, IEnumerable<string?> anchorPaths)
    {
        if (modelPath is not null)
        {
            return File.Exists(modelPath) ? [modelPath] : [];
        }

        if (modelName is not { Length: > 0 } || modelName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return [];
        }

        string fileName = modelName + ".rvt";
        var directories = new Dictionary<string, DirectoryInfo>(StringComparer.OrdinalIgnoreCase);
        var projectDirectories = new Dictionary<string, DirectoryInfo>(StringComparer.OrdinalIgnoreCase);
        var searched = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string? path in anchorPaths)
        {
            if (path is null || !Path.IsPathRooted(path) || new FileInfo(path).Directory is not { } directory
                || directories.ContainsKey(directory.FullName))
            {
                continue;
            }

            directories.Add(directory.FullName, directory);
            if (FindProjectDirectory(directory, path) is { } project)
            {
                projectDirectories[project.FullName] = project;
            }
        }

        var modelFolders = projectDirectories.Values.SelectMany(project => GetChildren(project))
            .SelectMany(folder => folder.Name.EndsWith("_RVT", StringComparison.OrdinalIgnoreCase) ? [folder] : GetChildren(folder, "*_RVT"));
        string[] nearby = directories.Values.SelectMany(directory => Search(directory, depth: 0))
            .Concat(modelFolders.SelectMany(folder => Search(folder, depth: 1)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToArray();
        if (nearby.Length > 0)
        {
            return nearby;
        }

        return directories.Values.SelectMany(directory => Search(directory, depth: directory.Parent is null ? 0 : 1))
            .Concat(projectDirectories.Values.SelectMany(project => Search(project, ProjectSearchDepth)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToArray();

        IEnumerable<string> Search(DirectoryInfo directory, int depth)
        {
            if (searched.TryGetValue(directory.FullName, out int previousDepth) && previousDepth >= depth)
            {
                yield break;
            }

            searched[directory.FullName] = depth;
            string candidate = Path.Combine(directory.FullName, fileName);
            if (File.Exists(candidate))
            {
                yield return candidate;
            }
            if (depth == 0)
            {
                yield break;
            }

            foreach (DirectoryInfo child in GetChildren(directory))
            {
                foreach (string match in Search(child, depth - 1))
                {
                    yield return match;
                }
            }
        }
    }

    private static DirectoryInfo? FindProjectDirectory(DirectoryInfo directory, string path)
    {
        for (DirectoryInfo? ancestor = directory; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor.Name.Equals("01_PROJECT", StringComparison.OrdinalIgnoreCase))
            {
                return ancestor;
            }
        }

        string sectionPath = DirectoryLocator.GetBaseDirectory(path, out _, out _);
        if (!directory.FullName.Equals(sectionPath, StringComparison.OrdinalIgnoreCase)
            && Directory.GetParent(sectionPath) is { Parent: not null } sectionParent)
        {
            return sectionParent;
        }

        return null;
    }

    private static IEnumerable<DirectoryInfo> GetChildren(DirectoryInfo directory, string pattern = "*")
    {
        try
        {
            return directory.GetDirectories(pattern).Where(child => (child.Attributes & FileAttributes.ReparsePoint) == 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
