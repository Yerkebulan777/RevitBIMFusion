using CommonUtils.FileSystem;
using System.IO;
using System.Xml.Linq;

namespace ClashWorksModule.Core;

internal enum ClashWallGroup
{
    None = 0,
    Cut = 1,
    Skip = 2,
    Manual = 3,
}

internal static class ClashWallPrefix
{
    /// <summary>
    /// Extracts leading letters from a wall instance comment, uppercases them, and maps the 12 Latin
    /// homoglyphs to uppercase Cyrillic. Returns an empty string when the comment has no leading letters.
    /// </summary>
    public static string Extract(string? comment)
    {
        if (string.IsNullOrEmpty(comment))
        {
            return "";
        }

        string text = comment!;
        int start = 0;
        while (start < text.Length && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        int end = start;
        bool changed = false;
        while (end < text.Length && char.IsLetter(text[end]))
        {
            if (NormalizeChar(text[end]) != text[end])
            {
                changed = true;
            }
            end++;
        }

        int length = end - start;
        if (length == 0)
        {
            return "";
        }
        if (!changed)
        {
            return start == 0 && end == text.Length ? text : text.Substring(start, length);
        }

        char[] chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = NormalizeChar(text[start + i]);
        }
        return new string(chars);
    }

    private static char NormalizeChar(char ch) => char.ToUpperInvariant(ch) switch
    {
        'A' => 'А',
        'B' => 'В',
        'C' => 'С',
        'E' => 'Е',
        'H' => 'Н',
        'K' => 'К',
        'M' => 'М',
        'O' => 'О',
        'P' => 'Р',
        'T' => 'Т',
        'X' => 'Х',
        'Y' => 'У',
        var upper => upper,
    };
}

internal sealed class ClashWallGroupSettings
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "Settings",
        "ClashWallGroups.xml");

    private const string RootName = "ClashWallGroupSettings";
    private const string CutElementName = "Cut";
    private const string SkipElementName = "Skip";
    private const string PrefixElementName = "Prefix";
    private const string EmptyPrefixElementName = "EmptyPrefixGroup";

    private readonly string[] _cutPrefixes;
    private readonly string[] _skipPrefixes;

    public ClashWallGroupSettings(
        IEnumerable<string>? cutPrefixes = null,
        IEnumerable<string>? skipPrefixes = null,
        ClashWallGroup emptyPrefixGroup = ClashWallGroup.Manual)
    {
        string[] normalizedSkip = NormalizeList(skipPrefixes);
        var skipSet = new HashSet<string>(normalizedSkip, StringComparer.Ordinal);
        string[] normalizedCut = NormalizeList(cutPrefixes)
            .Where(prefix => !skipSet.Contains(prefix))
            .ToArray();

        _cutPrefixes = normalizedCut;
        _skipPrefixes = normalizedSkip;
        EmptyPrefixGroup = ClampGroup(emptyPrefixGroup);
    }

    public IReadOnlyList<string> CutPrefixes => _cutPrefixes;
    public IReadOnlyList<string> SkipPrefixes => _skipPrefixes;
    public ClashWallGroup EmptyPrefixGroup { get; }

    public ClashWallGroup ClassifyPrefix(string? normalizedPrefix)
    {
        if (normalizedPrefix is null)
        {
            return ClashWallGroup.None;
        }
        if (normalizedPrefix.Length == 0)
        {
            return EmptyPrefixGroup;
        }
        if (Array.BinarySearch(_skipPrefixes, normalizedPrefix, StringComparer.Ordinal) >= 0)
        {
            return ClashWallGroup.Skip;
        }
        if (Array.BinarySearch(_cutPrefixes, normalizedPrefix, StringComparer.Ordinal) >= 0)
        {
            return ClashWallGroup.Cut;
        }
        return ClashWallGroup.Manual;
    }

    public ClashWallGroupSettings WithPrefixGroup(string? rawPrefix, ClashWallGroup group)
    {
        string normalized = ClashWallPrefix.Extract(rawPrefix);
        ClashWallGroup clamped = ClampGroup(group);
        if (normalized.Length == 0)
        {
            return new ClashWallGroupSettings(_cutPrefixes, _skipPrefixes, clamped);
        }

        var cut = new HashSet<string>(_cutPrefixes, StringComparer.Ordinal);
        var skip = new HashSet<string>(_skipPrefixes, StringComparer.Ordinal);
        cut.Remove(normalized);
        skip.Remove(normalized);

        if (clamped == ClashWallGroup.Cut)
        {
            cut.Add(normalized);
        }
        else if (clamped == ClashWallGroup.Skip)
        {
            skip.Add(normalized);
        }

        return new ClashWallGroupSettings(cut, skip, EmptyPrefixGroup);
    }

    public static ClashWallGroupSettings Load(string? path = null)
    {
        string targetPath = path ?? FilePath;
        if (!File.Exists(targetPath))
        {
            return new ClashWallGroupSettings();
        }

        try
        {
            XDocument document = XDocument.Load(targetPath);
            XElement? root = document.Root;
            if (root is null || root.Name != RootName)
            {
                return new ClashWallGroupSettings();
            }

            string[] cut = ReadPrefixes(root, CutElementName);
            string[] skip = ReadPrefixes(root, SkipElementName);
            ClashWallGroup emptyGroup = ReadGroup(root, EmptyPrefixElementName, ClashWallGroup.Manual);
            return new ClashWallGroupSettings(cut, skip, emptyGroup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return new ClashWallGroupSettings();
        }
    }

    public void Save(string? path = null)
    {
        string targetPath = path ?? FilePath;
        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        var root = new XElement(
            RootName,
            new XElement(
                CutElementName,
                _cutPrefixes.Select(prefix => new XElement(PrefixElementName, prefix))),
            new XElement(
                SkipElementName,
                _skipPrefixes.Select(prefix => new XElement(PrefixElementName, prefix))),
            new XElement(EmptyPrefixElementName, EmptyPrefixGroup.ToString()));

        var document = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        // Write a temp file and swap it in: a crash mid-save must not leave a cut-off settings file.
        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            document.Save(tempPath);
            FileCleaner.MoveOver(tempPath, targetPath);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tempPath);
        }
    }

    private static string[] NormalizeList(IEnumerable<string>? prefixes) =>
        prefixes?.Select(ClashWallPrefix.Extract)
            .Where(prefix => prefix.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(prefix => prefix, StringComparer.Ordinal)
            .ToArray() ?? [];

    private static ClashWallGroup ClampGroup(ClashWallGroup group) =>
        group is ClashWallGroup.Cut or ClashWallGroup.Skip or ClashWallGroup.Manual
            ? group
            : ClashWallGroup.Manual;

    private static string[] ReadPrefixes(XElement root, string sectionName) =>
        root.Element(sectionName)?.Elements(PrefixElementName).Select(element => element.Value).ToArray() ?? [];

    private static ClashWallGroup ReadGroup(XElement root, string elementName, ClashWallGroup fallback)
    {
        string? text = root.Element(elementName)?.Value;
        return Enum.TryParse(text, ignoreCase: true, out ClashWallGroup value) && value is ClashWallGroup.Cut or ClashWallGroup.Skip or ClashWallGroup.Manual
            ? value
            : fallback;
    }
}

internal sealed record ClashWallPrefixStats(string Prefix, int WallCount, string[] SampleComments);

internal sealed record ClashWallScanSnapshot(
    string ModelName,
    ClashWallPrefixStats[] Prefixes,
    IReadOnlyDictionary<long, string> WallPrefixById)
{
    private const int MaxSampleCount = 3;

    private sealed class PrefixBucket
    {
        public int Count;
        public HashSet<string> Samples { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static ClashWallScanSnapshot Build(string modelName, IEnumerable<(long WallId, string? Comment)> walls)
    {
        int capacity = walls is ICollection<(long WallId, string? Comment)> collection ? collection.Count : 0;
        var prefixById = new Dictionary<long, string>(capacity);
        var buckets = new Dictionary<string, PrefixBucket>(StringComparer.Ordinal);

        foreach ((long wallId, string? comment) in walls)
        {
            string prefix = ClashWallPrefix.Extract(comment);
            prefixById[wallId] = prefix;

            if (!buckets.TryGetValue(prefix, out PrefixBucket? bucket))
            {
                bucket = new PrefixBucket();
                buckets[prefix] = bucket;
            }
            bucket.Count++;

            if (!string.IsNullOrEmpty(comment))
            {
                string text = comment!;
                string trimmed = char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[text.Length - 1])
                    ? text.Trim()
                    : text;
                if (trimmed.Length > 0)
                {
                    bucket.Samples.Add(trimmed);
                }
            }
        }

        ClashWallPrefixStats[] prefixes = buckets
            .OrderBy(pair => pair.Key.Length == 0 ? 1 : 0)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair =>
            {
                string[] topSamples = pair.Value.Samples
                    .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase)
                    .Take(MaxSampleCount)
                    .ToArray();
                return new ClashWallPrefixStats(pair.Key, pair.Value.Count, topSamples);
            })
            .ToArray();

        return new ClashWallScanSnapshot(modelName, prefixes, prefixById);
    }

    public static string? FindWallPrefix(
        ClashIssue issue,
        (string ModelName, string ModelPath, string? CentralPath) projectKey,
        IReadOnlyDictionary<long, string> wallPrefixById)
    {
        return Lookup(issue.FirstElement) ?? Lookup(issue.SecondElement);

        string? Lookup(ClashElement? element)
        {
            if (element is null || !element.MatchesProject(projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath))
            {
                return null;
            }

            return wallPrefixById.TryGetValue(element.Id, out string? prefix) ? prefix : null;
        }
    }
}
