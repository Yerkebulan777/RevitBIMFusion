using CommonUtils.FileSystem;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RevitUtils.Helpers;

public static class LinkFileSearch
{
    private const string ProjectDirectoryName = "01_PROJECT";

    /// <summary>
    /// Finds up to two RVT candidates. An explicit model path takes precedence.
    /// Searches by name under the RVT folders of the section the model name points to, or of every section when
    /// the name has none or the project has no such folder. Skips '#' and Revit backup directories.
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
        string? section = DirectoryLocator.FindNameSection(modelName);
        var subfolders = new List<DirectoryInfo>();
        var modelFolders = anchorPaths.OfType<string>()
            .Where(Path.IsPathRooted)
            .Select(FindProjectDirectory)
            .OfType<string>()
            .GroupBy(ToUncPath, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .SelectMany(path => GetSectionFolders(new DirectoryInfo(path), section))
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

    private static DirectoryInfo[] GetSectionFolders(DirectoryInfo project, string? section)
    {
        DirectoryInfo[] all = [.. GetSearchableSubdirectories(project)];
        DirectoryInfo[] own = section is null
            ? []
            : [.. all.Where(folder => DirectoryLocator.FindNameSection(folder.Name) == section)];
        return own.Length > 0 ? own : all;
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

    // A mapped drive (B:\…) and its share (\\server\share\…) are one folder; compare them in UNC form.
    internal static string ToUncPath(string path)
    {
        if (path.Length < 2 || path[1] != ':')
        {
            return path;
        }

        var remote = new StringBuilder(260);
        int length = remote.Capacity;
        return WNetGetConnection(path.Substring(0, 2), remote, ref length) == 0
            ? remote.ToString().TrimEnd('\\') + path.Substring(2)
            : path;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetGetConnectionW", ExactSpelling = true)]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

    private static bool IsIgnoredPath(DirectoryInfo? directory) =>
        DirectoryLocator.EnumerateSelfAndParents(directory).Any(IsIgnoredDirectory);

    private static IEnumerable<DirectoryInfo> GetSearchableSubdirectories(DirectoryInfo directory) =>
        DirectoryLocator.GetSubdirectories(directory).Where(child => !IsIgnoredDirectory(child)
            // Revit keeps only data files in <model>_backup, and these folders outnumber the model folders.
            && !child.Name.EndsWith("_backup", StringComparison.OrdinalIgnoreCase));

    private static bool IsIgnoredDirectory(DirectoryInfo directory) => directory.Name.Contains("#", StringComparison.Ordinal);
}
