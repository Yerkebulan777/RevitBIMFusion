using System.Text.RegularExpressions;

namespace RevitUtils.Helpers;

public enum LinkFileStatus
{
    /// <summary>The report names neither a path nor a model.</summary>
    Unidentified,
    /// <summary>The link is in Manage Links and loaded.</summary>
    Loaded,
    /// <summary>The link was unloaded and has just been loaded.</summary>
    LoadedNow,
    /// <summary>The link is in Manage Links and its file exists, but Revit could not load it.</summary>
    LoadFailed,
    /// <summary>A link with the same model name is in Manage Links under another path.</summary>
    PathMismatch,
    /// <summary>No such link in Manage Links; the file itself exists or the report gave no path.</summary>
    NotInProject,
    /// <summary>No file at the path the report or the link points to.</summary>
    FileNotFound,
}

/// <param name="LinkPath">Path of the matched link in Manage Links, or of the same-name link on a path mismatch.</param>
public readonly record struct LinkFileCheck(LinkFileStatus Status, string? LinkPath);

/// <summary>A link from Manage Links. Path is null when Revit cannot tell where the file is.</summary>
public readonly record struct LinkEntry(string? Path, string Name, bool IsLoaded)
{
    public string? TypeName { get; init; }
    public string? DocumentPath { get; init; }
    public string? CentralPath { get; init; }
    public bool IsNested { get; init; }
}

/// <summary>
/// Decides what a link named by an external report (Navisworks) needs. Kept free of the Revit API so it can be tested.
/// A full disk path in the report is binding: only a link from that very file stands for it, and a same-name link from
/// another folder is neither used nor loaded. Without one, links matching by model name (loaded first) are reused.
/// </summary>
public static class LinkFileRules
{
    /// <summary>NeedsLoad is internal to the decision: the caller loads the link at <paramref name="index"/>.</summary>
    public enum Decision { Unidentified, Loaded, NeedsLoad, PathMismatch, NotInProject, FileNotFound }

    // Three number fields and the section, a letter with or without a number: 3343_01_01_S2, 3343_02_01_P.
    private static readonly Regex _section = new(@"^\d+_\d+_\d+_\p{L}\d*(?=_)", RegexOptions.CultureInvariant);

    public static (Decision Decision, int Index) Decide(IReadOnlyList<LinkEntry> links, string? reportPath, string? reportName, Func<string, bool> fileExists)
    {
        (string? targetPath, string? pathModelName, string? targetName) = ParseTarget(reportPath, reportName);
        if (targetPath is null && targetName is null)
        {
            return (Decision.Unidentified, -1);
        }

        bool strict = targetPath is not null && IsDiskPath(targetPath);
        if (strict)
        {
            // No names: the name passes below then match nothing.
            (targetName, pathModelName) = (null, null);
        }

        // Priority 1: already-loaded links (top-level before nested, exact path before model name).
        int loadedExactTop = FindFirst(links, link => link.IsLoaded && !link.IsNested && MatchesPath(link, targetPath));
        if (loadedExactTop >= 0)
        {
            return (Decision.Loaded, loadedExactTop);
        }

        int loadedExactNested = FindFirst(links, link => link.IsLoaded && link.IsNested && MatchesPath(link, targetPath));
        if (loadedExactNested >= 0)
        {
            return (Decision.Loaded, loadedExactNested);
        }

        int loadedNameTop = FindFirst(links, link => link.IsLoaded && !link.IsNested && MatchesName(link, targetName, pathModelName));
        if (loadedNameTop >= 0)
        {
            return (Decision.Loaded, loadedNameTop);
        }

        int loadedNameNested = FindFirst(links, link => link.IsLoaded && link.IsNested && MatchesName(link, targetName, pathModelName));
        if (loadedNameNested >= 0)
        {
            return (Decision.Loaded, loadedNameNested);
        }

        // Priority 2: unloaded links already in Manage Links (loadable entries first, never NotInProject if any entry matches).
        int loadableTopPath = FindFirst(links, link => !link.IsLoaded && !link.IsNested && MatchesPath(link, targetPath) && CanLoad(link, fileExists));
        if (loadableTopPath >= 0)
        {
            return (Decision.NeedsLoad, loadableTopPath);
        }

        int loadableTopName = FindFirst(links, link => !link.IsLoaded && !link.IsNested && MatchesName(link, targetName, pathModelName) && CanLoad(link, fileExists));
        if (loadableTopName >= 0)
        {
            return (Decision.NeedsLoad, loadableTopName);
        }

        int loadableNestedPath = FindFirst(links, link => !link.IsLoaded && link.IsNested && MatchesPath(link, targetPath));
        if (loadableNestedPath >= 0)
        {
            return (Decision.NeedsLoad, loadableNestedPath);
        }

        int loadableNestedName = FindFirst(links, link => !link.IsLoaded && link.IsNested && MatchesName(link, targetName, pathModelName));
        if (loadableNestedName >= 0)
        {
            return (Decision.NeedsLoad, loadableNestedName);
        }

        int unloadablePath = FindFirst(links, link => !link.IsLoaded && MatchesPath(link, targetPath));
        if (unloadablePath >= 0)
        {
            return (Decision.FileNotFound, unloadablePath);
        }

        int unloadableName = FindFirst(links, link => !link.IsLoaded && MatchesName(link, targetName, pathModelName));
        if (unloadableName >= 0)
        {
            return (Decision.FileNotFound, unloadableName);
        }

        // Priority 3: no entry stands for the target.
        if (!strict)
        {
            return (Decision.NotInProject, -1);
        }

        // Asked before the disk: the same-name link is another file whether or not the report's file is still there.
        // A nested link does not stop the report's file from being added.
        string modelName = GetModelName(targetPath!);
        int other = FindFirst(links, link => !link.IsNested && MatchesCandidateName(link, modelName.AsSpan()));
        if (other >= 0)
        {
            return (Decision.PathMismatch, other);
        }

        return fileExists(targetPath!) ? (Decision.NotInProject, -1) : (Decision.FileNotFound, -1);
    }

    public static bool HasMatchingLink(IReadOnlyList<LinkEntry> links, string? reportPath, string? reportName = null)
    {
        (string? targetPath, string? pathModelName, string? targetName) = ParseTarget(reportPath, reportName);
        if (targetPath is null && targetName is null)
        {
            return false;
        }

        // A nested link counts only by its path: it belongs to its parent, so its name must not block adding the file.
        return FindFirst(links, link => MatchesPath(link, targetPath) || (!link.IsNested && MatchesName(link, targetName, pathModelName))) >= 0;
    }

    /// <summary>True for a link that has the file name of a full report path and lies in none of the report's folders.</summary>
    public static bool IsOtherFolderCopy(LinkEntry link, IReadOnlyCollection<string> reportPaths) =>
        reportPaths.Any(path => IsDiskPath(path) && MatchesCandidateName(link, GetModelNameSpan(path.AsSpan())))
        && !reportPaths.Any(path => MatchesPath(link, path));

    /// <summary>
    /// Selects loaded top-level links in <paramref name="links"/> that are not needed by <paramref name="requiredLinks"/>.
    /// Keeps a top-level root link when a nested link under it matches a required link via <paramref name="findRootIndex"/>.
    /// </summary>
    public static int[] SelectLinksToUnload(
        IReadOnlyList<LinkEntry> links,
        IReadOnlyList<(string? ReportPath, string? ReportName)> requiredLinks,
        Func<int, int>? findRootIndex = null)
    {
        bool[] kept = new bool[links.Count];
        foreach ((string? reportPath, string? reportName) in requiredLinks)
        {
            (string? targetPath, string? pathModelName, string? targetName) = ParseTarget(reportPath, reportName);
            if (targetPath is null && targetName is null)
            {
                continue;
            }

            for (int index = 0; index < links.Count; index++)
            {
                if (!MatchesPath(links[index], targetPath) && !MatchesName(links[index], targetName, pathModelName))
                {
                    continue;
                }

                kept[index] = true;
                if (links[index].IsNested && findRootIndex is not null)
                {
                    int root = findRootIndex(index);
                    if ((uint)root < (uint)kept.Length)
                    {
                        kept[root] = true;
                    }
                }
            }
        }

        return Enumerable.Range(0, links.Count)
            .Where(i => links[i].IsLoaded && !links[i].IsNested && !kept[i])
            .ToArray();
    }

    /// <summary>
    /// The top-level links of the building section the model belongs to, by the common start of their names:
    /// 3343_01_01_S2 for 3343_01_01_S2_KJ01_01_M3. All of them when the model is not named so: none can be ruled out then.
    /// </summary>
    public static LinkEntry[] SelectSectionLinks(IReadOnlyList<LinkEntry> links, string modelName)
    {
        string section = ReadSection(modelName);
        return links
            .Where(link => !link.IsNested && (section.Length == 0
                || string.Equals(ReadSection(link.TypeName ?? link.Name), section, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    internal static bool MatchesPath(LinkEntry link, string? targetPath)
    {
        if (targetPath is null)
        {
            return false;
        }

        return (link.Path is not null && SamePath(link.Path, targetPath))
            || (link.DocumentPath is not null && SamePath(link.DocumentPath, targetPath))
            || (link.CentralPath is not null && SamePath(link.CentralPath, targetPath));
    }

    private static string ReadSection(string name) => _section.Match(name).Value;

    private static (string? TargetPath, string? PathModelName, string? TargetName) ParseTarget(string? reportPath, string? reportName)
    {
        string? targetPath = string.IsNullOrWhiteSpace(reportPath) ? null : reportPath;
        string? pathModelName = targetPath is not null ? GetModelName(targetPath) : null;
        string? targetName = !string.IsNullOrWhiteSpace(reportName) ? GetModelName(reportName!) : pathModelName;
        return (targetPath, pathModelName, targetName);
    }

    private static bool CanLoad(LinkEntry link, Func<string, bool> fileExists) =>
        link.IsNested || link.Path is null || !IsDiskPath(link.Path) || fileExists(link.Path);

    private static bool MatchesName(LinkEntry link, string? targetName, string? pathModelName) =>
        MatchesCandidateName(link, targetName.AsSpan()) || MatchesCandidateName(link, pathModelName.AsSpan());

    private static bool MatchesCandidateName(LinkEntry link, ReadOnlySpan<char> expectedName)
    {
        if (expectedName.Trim().IsEmpty)
        {
            return false;
        }

        return SameName(link.Name, expectedName)
            || SameName(link.Path, expectedName)
            || SameName(link.TypeName, expectedName)
            || SameName(link.DocumentPath, expectedName)
            || SameName(link.CentralPath, expectedName);
    }

    /// <summary>File name without ".rvt"; never throws on characters that Path.GetFileName rejects on .NET Framework.</summary>
    public static string GetModelName(string pathOrName) => GetModelNameSpan(pathOrName.AsSpan()).ToString();

    private static ReadOnlySpan<char> GetModelNameSpan(ReadOnlySpan<char> pathOrName)
    {
        ReadOnlySpan<char> name = pathOrName.Trim();
        name = name[(name.LastIndexOfAny('\\', '/') + 1)..];
        return name.EndsWith(".rvt".AsSpan(), StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>A copy saved from a detached open ("..._отсоединено"): never linked, removed when already linked.</summary>
    public static bool IsDetachedCopy(string pathOrName) =>
        GetModelNameSpan(pathOrName.AsSpan()).EndsWith("отсоединено".AsSpan(), StringComparison.OrdinalIgnoreCase);

    /// <summary>True for "C:\..." and "\\server\..." paths, the only ones File.Exists can answer for.</summary>
    public static bool IsDiskPath(string path) => IsDiskPath(path.AsSpan());

    public static bool IsDiskPath(ReadOnlySpan<char> path)
    {
        path = path.Trim();
        return path.Length > 2
            && ((path[0] == '\\' && path[1] == '\\')
                || (path[0] == '/' && path[1] == '/')
                || (char.IsLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'));
    }

    public static string NormalizePath(string path) => path.Trim().Replace('/', '\\');

    public static bool SamePath(string first, string second)
    {
        string normalizedFirst = NormalizePath(first);
        string normalizedSecond = NormalizePath(second);
        if (string.Equals(normalizedFirst, normalizedSecond, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // The share name is asked only for paths that could be one file under a drive letter and under its share:
        // a drive maps to one share, so two paths that differ on it stay different.
        // shortcut: an IP against a host name, DFS or subst still differ; resolve them if such reports appear.
        bool oneDrive = normalizedFirst.Length > 1 && normalizedFirst[1] == ':'
            && normalizedSecond.AsSpan().StartsWith(normalizedFirst.AsSpan(0, 2), StringComparison.OrdinalIgnoreCase);
        return !oneDrive
            && GetModelNameSpan(normalizedFirst.AsSpan()).Equals(GetModelNameSpan(normalizedSecond.AsSpan()), StringComparison.OrdinalIgnoreCase)
            && string.Equals(LinkFileSearch.ToUncPath(normalizedFirst), LinkFileSearch.ToUncPath(normalizedSecond), StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameName(string? linkName, ReadOnlySpan<char> reportName)
    {
        ReadOnlySpan<char> first = GetModelNameSpan(linkName.AsSpan());
        ReadOnlySpan<char> second = GetModelNameSpan(reportName);
        return first.Length > 0 && first.Equals(second, StringComparison.OrdinalIgnoreCase);
    }

    private static int FindFirst(IReadOnlyList<LinkEntry> links, Func<LinkEntry, bool> match)
    {
        for (int index = 0; index < links.Count; index++)
        {
            if (match(links[index]))
            {
                return index;
            }
        }
        return -1;
    }
}
