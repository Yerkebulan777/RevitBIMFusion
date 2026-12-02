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
public readonly record struct LinkEntry(string? Path, string Name, bool IsLoaded);

/// <summary>
/// Decides what a link named by an external report (Navisworks) needs. Kept free of the Revit API so it can be tested.
/// A report path must match exactly: two models with the same file name in different folders are different links.
/// </summary>
public static class LinkFileRules
{
    /// <summary>NeedsLoad is internal to the decision: the caller loads the link at <paramref name="index"/>.</summary>
    public enum Decision { Unidentified, Loaded, NeedsLoad, PathMismatch, NotInProject, FileNotFound }

    public static (Decision Decision, int Index) Decide(IReadOnlyList<LinkEntry> links, string? reportPath, string? reportName, Func<string, bool> fileExists)
    {
        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            int exact = IndexOf(links, link => link.Path is not null && SamePath(link.Path, reportPath!));
            if (exact >= 0)
            {
                return links[exact].IsLoaded ? (Decision.Loaded, exact)
                    : fileExists(reportPath!) ? (Decision.NeedsLoad, exact)
                    : (Decision.FileNotFound, exact);
            }

            string name = GetModelName(reportPath!);
            int sameName = IndexOf(links, link => SameName(link.Name, name));
            if (sameName >= 0)
            {
                return (Decision.PathMismatch, sameName);
            }

            return fileExists(reportPath!) ? (Decision.NotInProject, -1) : (Decision.FileNotFound, -1);
        }

        if (!string.IsNullOrWhiteSpace(reportName))
        {
            // Without a path the name is all we have; a loaded copy wins over an unloaded duplicate.
            int loaded = IndexOf(links, link => link.IsLoaded && SameName(link.Name, reportName!));
            if (loaded >= 0)
            {
                return (Decision.Loaded, loaded);
            }

            int unloaded = IndexOf(links, link => SameName(link.Name, reportName!));
            if (unloaded < 0)
            {
                return (Decision.NotInProject, -1);
            }

            string? path = links[unloaded].Path;
            // A cloud or Revit Server path (BIM 360://...) is not on disk, so only Revit can tell whether it loads.
            return path is null || !IsDiskPath(path) || fileExists(path) ? (Decision.NeedsLoad, unloaded) : (Decision.FileNotFound, unloaded);
        }

        return (Decision.Unidentified, -1);
    }

    /// <summary>File name without ".rvt"; never throws on characters that Path.GetFileName rejects on .NET Framework.</summary>
    public static string GetModelName(string pathOrName)
    {
        string name = pathOrName.Trim();
        name = name.Substring(name.LastIndexOfAny(['\\', '/']) + 1);
        return name.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
    }

    /// <summary>True for "C:\..." and "\\server\..." paths, the only ones File.Exists can answer for.</summary>
    public static bool IsDiskPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || (path.Length > 2 && path[1] == ':' && char.IsLetter(path[0]));

    public static bool SamePath(string first, string second) =>
        string.Equals(first.Trim().Replace('/', '\\'), second.Trim().Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);

    private static bool SameName(string linkName, string reportName) =>
        string.Equals(GetModelName(linkName), GetModelName(reportName), StringComparison.OrdinalIgnoreCase);

    private static int IndexOf(IReadOnlyList<LinkEntry> links, Func<LinkEntry, bool> match)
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
