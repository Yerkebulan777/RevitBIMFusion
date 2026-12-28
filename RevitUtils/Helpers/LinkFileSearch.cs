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
    /// Searches by name under the RVT folders of the section the model name points to, then in any subfolder of
    /// that section. When the name has none or the project has no such folder, searches the RVT folders of every
    /// section. Skips '#' and Revit backup directories.
    /// </summary>
    public static string[] Find(string? modelPath, string? modelName, IEnumerable<string?> anchorPaths)
    {
        // Only a full disk path is binding; any other one is searched by name.
        if (modelPath is not null && LinkFileRules.IsDiskPath(modelPath))
        {
            return PathValidator.IsValidFilePath(modelPath) && !IsIgnoredPath(new FileInfo(modelPath).Directory) && File.Exists(modelPath)
                ? [modelPath] : [];
        }

        if (modelName is not { Length: > 0 } || modelName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return [];
        }

        string fileName = modelName + ".rvt";
        string? modelSection = DirectoryLocator.FindNameSection(modelName);
        (DirectoryInfo Folder, bool IsModelSection)[] sections = FindProjectDirectories(anchorPaths)
            .SelectMany(project => GetSectionFolders(project, modelSection))
            .ToArray();

        IEnumerable<DirectoryInfo> rvtFolders = sections.SelectMany(section => GetRvtFolders(section.Folder));
        string[] nearby = FindMatches(rvtFolders.SelectMany(GetWorkingFolders));
        if (nearby.Length > 0)
        {
            return nearby;
        }

        // The whole tree only of the model's own section: walking every section of a project share takes over a minute.
        IEnumerable<DirectoryInfo> ownSections = sections.Where(section => section.IsModelSection).Select(section => section.Folder);
        IEnumerable<DirectoryInfo> otherRvtFolders = sections.Where(section => !section.IsModelSection)
            .SelectMany(section => GetRvtFolders(section.Folder));
        IEnumerable<DirectoryInfo> deepFolders = ownSections.Concat(otherRvtFolders).SelectMany(EnumerateTree);
        return FindMatches(deepFolders);

        string[] FindMatches(IEnumerable<DirectoryInfo> directories)
        {
            IEnumerable<string> candidates = directories.Select(directory => Path.Combine(directory.FullName, fileName))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            string[] matches = candidates.Where(File.Exists).Take(2).ToArray();
            return matches;
        }
    }

    private static IEnumerable<DirectoryInfo> FindProjectDirectories(IEnumerable<string?> anchorPaths)
    {
        IEnumerable<string> rootedPaths = anchorPaths.OfType<string>().Where(Path.IsPathRooted);
        IEnumerable<string> projects = rootedPaths.Select(FindProjectDirectory).OfType<string>();
        return projects.GroupBy(ToUncPath, StringComparer.OrdinalIgnoreCase)
            .Select(group => new DirectoryInfo(group.First()));
    }

    // The folders of the model's section where the project has them, otherwise every section folder.
    private static IEnumerable<(DirectoryInfo Folder, bool IsModelSection)> GetSectionFolders(DirectoryInfo project, string? modelSection)
    {
        DirectoryInfo[] projectFolders = [.. GetSearchableSubdirectories(project)];
        DirectoryInfo[] modelSectionFolders = [.. projectFolders.Where(folder =>
            modelSection is not null && DirectoryLocator.FindNameSection(folder.Name) == modelSection)];
        bool found = modelSectionFolders.Length > 0;
        DirectoryInfo[] searched = found ? modelSectionFolders : projectFolders;
        return searched.Select(folder => (folder, found));
    }

    private static IEnumerable<DirectoryInfo> GetRvtFolders(DirectoryInfo sectionFolder) =>
        GetSearchableSubdirectories(sectionFolder)
            .Where(directory => directory.Name.Contains("RVT", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<DirectoryInfo> GetWorkingFolders(DirectoryInfo rvtFolder) =>
        [rvtFolder, .. GetSearchableSubdirectories(rvtFolder)];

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
    public static string ToUncPath(string path)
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
