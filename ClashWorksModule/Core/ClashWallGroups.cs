using CommonUtils.FileSystem;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace ClashWorksModule.Core;

internal enum ClashHostKind
{
    None = 0,
    Wall = 1,
    Floor = 2,
}

internal enum ClashWallGroup
{
    None = 0,
    Cut = 1,
    Skip = 2,
    Manual = 3,
}

/// <summary>One row of the groups window. An empty element type: a clash with no type from a link.</summary>
internal readonly record struct ClashGroupKey(ClashHostKind Kind, string Prefix, string ElementType = "")
{
    /// <summary>A linked element whose type the report path does not give: its own row, never the in-model one.</summary>
    public const string UnreadType = "(тип не прочитан)";

    /// <summary>One line without the characters XML cannot store, so a saved rule finds its type again.</summary>
    public static string NormalizeType(string name) =>
        string.Join(" ", new string(name.Where(XmlConvert.IsXmlChar).ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

internal static class ClashWallPrefix
{
    /// <summary>
    /// Extracts leading letters from a wall or floor instance mark, uppercases them, and maps the 12 Latin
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
    private const string FloorsElementName = "Floors";
    private const string CutElementName = "Cut";
    private const string SkipElementName = "Skip";
    private const string PrefixElementName = "Prefix";
    private const string EmptyPrefixElementName = "EmptyPrefixGroup";
    private const string ElementTypesElementName = "ElementTypes";
    private const string ElementTypeElementName = "ElementType";

    private sealed record Rules(string[] Cut, string[] Skip, ClashWallGroup Empty);
    private readonly Rules _walls;
    private readonly Rules _floors;
    private readonly Dictionary<ClashGroupKey, ClashWallGroup> _elementTypes;

    public ClashWallGroupSettings(
        IEnumerable<string>? cutPrefixes = null,
        IEnumerable<string>? skipPrefixes = null,
        ClashWallGroup emptyPrefixGroup = ClashWallGroup.Manual,
        IEnumerable<string>? floorCutPrefixes = null,
        IEnumerable<string>? floorSkipPrefixes = null,
        ClashWallGroup floorEmptyPrefixGroup = ClashWallGroup.Manual)
        : this(CreateRules(cutPrefixes, skipPrefixes, emptyPrefixGroup),
            CreateRules(floorCutPrefixes, floorSkipPrefixes, floorEmptyPrefixGroup),
            ClashWallGroup.None, ClashWallGroup.None, [])
    {
    }

    private ClashWallGroupSettings(Rules walls, Rules floors, ClashWallGroup allWalls, ClashWallGroup allFloors,
        Dictionary<ClashGroupKey, ClashWallGroup> elementTypes)
    {
        _walls = walls;
        _floors = floors;
        AllWalls = allWalls;
        AllFloors = allFloors;
        _elementTypes = elementTypes;
    }

    private static Rules CreateRules(IEnumerable<string>? cut, IEnumerable<string>? skip, ClashWallGroup empty)
    {
        string[] skipped = NormalizeList(skip);
        string[] included = NormalizeList(cut, skipped);
        return new Rules(included, skipped, ClampGroup(empty));
    }

    // Round-trip legacy XML values for older add-in versions. Only prefix rules classify clashes.
    private ClashWallGroup AllWalls { get; }
    private ClashWallGroup AllFloors { get; }

    public IReadOnlyList<string> CutPrefixes => _walls.Cut;
    public IReadOnlyList<string> SkipPrefixes => _walls.Skip;
    public ClashWallGroup EmptyPrefixGroup => _walls.Empty;
    public IReadOnlyList<string> FloorCutPrefixes => _floors.Cut;
    public IReadOnlyList<string> FloorSkipPrefixes => _floors.Skip;
    public ClashWallGroup FloorEmptyPrefixGroup => _floors.Empty;

    /// <summary>Prefix and type pairs with their own rule.</summary>
    public IReadOnlyCollection<ClashGroupKey> ElementTypeKeys => _elementTypes.Keys;

    public (int Cut, int Skip, int Manual) CountGroups(IReadOnlyDictionary<ClashGroupKey, int> counts)
    {
        int cut = 0;
        int skip = 0;
        int manual = 0;
        foreach (var pair in counts)
        {
            switch (Classify(pair.Key))
            {
                case ClashWallGroup.Cut: cut += pair.Value; break;
                case ClashWallGroup.Skip: skip += pair.Value; break;
                case ClashWallGroup.Manual: manual += pair.Value; break;
            }
        }
        return (cut, skip, manual);
    }

    /// <summary>A linked element type is automated only by its own rule; the prefix rule covers clashes without a type.</summary>
    public ClashWallGroup Classify(ClashGroupKey key)
    {
        if (key.ElementType.Length == 0 || key.Kind == ClashHostKind.None)
        {
            return ClassifyPrefix(key.Kind, key.Prefix);
        }
        return _elementTypes.TryGetValue(key, out ClashWallGroup group) ? group : ClashWallGroup.Manual;
    }

    /// <summary>Whether the rules still allow auto-fix right before the model changes.</summary>
    /// <param name="liveType">Type of the linked element now; null for an element of the project model.</param>
    /// <param name="reportNamedLayer">The report named the insulation or lining of this element, not the element.</param>
    public bool AllowsAutoFix(ClashGroupKey reported, string? liveType, bool reportNamedLayer)
    {
        if (Classify(reported) != ClashWallGroup.Cut)
        {
            return false;
        }
        if (liveType is null || liveType == reported.ElementType)
        {
            return true;
        }

        ClashGroupKey live = reported with { ElementType = liveType };
        // The report could not name this element's type: the user's choice stands unless the live type is excluded.
        if (reportNamedLayer || reported.ElementType == ClashGroupKey.UnreadType)
        {
            return !_elementTypes.TryGetValue(live, out ClashWallGroup group) || group == ClashWallGroup.Cut;
        }
        // Otherwise the element was replaced since the export: the new type needs its own «Авто».
        return Classify(live) == ClashWallGroup.Cut;
    }

    public ClashWallGroupSettings WithGroup(ClashGroupKey key, ClashWallGroup group)
    {
        if (key.Kind == ClashHostKind.None)
        {
            return this;
        }

        key = key with { Prefix = ClashWallPrefix.Extract(key.Prefix) };
        ClashWallGroup clamped = ClampGroup(group);
        if (key.ElementType.Length == 0)
        {
            return ClassifyPrefix(key.Kind, key.Prefix) == clamped ? this : WithPrefixGroup(key.Kind, key.Prefix, clamped);
        }
        if (_elementTypes.TryGetValue(key, out ClashWallGroup current) && current == clamped)
        {
            return this;
        }

        // «Вручную» is stored too: AllowsAutoFix must tell it from a type nobody has set.
        var elementTypes = new Dictionary<ClashGroupKey, ClashWallGroup>(_elementTypes) { [key] = clamped };
        return new ClashWallGroupSettings(_walls, _floors, AllWalls, AllFloors, elementTypes);
    }

    private ClashWallGroup ClassifyPrefix(ClashHostKind kind, string prefix)
    {
        if (kind == ClashHostKind.None)
        {
            return ClashWallGroup.None;
        }

        Rules rules = kind == ClashHostKind.Floor ? _floors : _walls;
        if (prefix.Length == 0)
        {
            return rules.Empty;
        }
        if (Array.BinarySearch(rules.Skip, prefix, StringComparer.Ordinal) >= 0)
        {
            return ClashWallGroup.Skip;
        }
        if (Array.BinarySearch(rules.Cut, prefix, StringComparer.Ordinal) >= 0)
        {
            return ClashWallGroup.Cut;
        }
        return ClashWallGroup.Manual;
    }

    private ClashWallGroupSettings WithPrefixGroup(ClashHostKind kind, string prefix, ClashWallGroup group)
    {
        bool isFloor = kind == ClashHostKind.Floor;
        Rules rules = isFloor ? _floors : _walls;
        Rules updated = prefix.Length == 0
            ? rules with { Empty = group }
            : new Rules(UpdateList(rules.Cut, prefix, group == ClashWallGroup.Cut),
                UpdateList(rules.Skip, prefix, group == ClashWallGroup.Skip), rules.Empty);

        return new ClashWallGroupSettings(isFloor ? _walls : updated, isFloor ? updated : _floors, AllWalls, AllFloors, _elementTypes);
    }

    private static string[] UpdateList(string[] prefixes, string prefix, bool include)
    {
        int index = Array.BinarySearch(prefixes, prefix, StringComparer.Ordinal);
        if ((index >= 0) == include)
        {
            return prefixes;
        }

        // Keep ordinal order for ClassifyPrefix without sorting or normalizing unchanged entries.
        int position = include ? ~index : index;
        var result = new string[prefixes.Length + (include ? 1 : -1)];
        Array.Copy(prefixes, result, position);
        if (include)
        {
            result[position] = prefix;
        }
        int source = include ? position : position + 1;
        Array.Copy(prefixes, source, result, include ? position + 1 : position, prefixes.Length - source);
        return result;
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

            return new ClashWallGroupSettings(ReadRules(root), ReadRules(root.Element(FloorsElementName)),
                ReadGroup(root, nameof(AllWalls), ClashWallGroup.None),
                ReadGroup(root, nameof(AllFloors), ClashWallGroup.None),
                ReadElementTypes(root.Element(ElementTypesElementName)));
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
            new XElement(nameof(AllWalls), AllWalls),
            new XElement(nameof(AllFloors), AllFloors),
            WriteRules(_walls),
            new XElement(FloorsElementName, WriteRules(_floors)),
            new XElement(ElementTypesElementName, WriteElementTypes()));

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

    private static string[] NormalizeList(IEnumerable<string>? prefixes, string[]? excluded = null) =>
        prefixes?.Select(ClashWallPrefix.Extract)
            .Where(prefix => prefix.Length > 0)
            .Except(excluded ?? [], StringComparer.Ordinal)
            .OrderBy(prefix => prefix, StringComparer.Ordinal)
            .ToArray() ?? [];

    private static ClashWallGroup ClampGroup(ClashWallGroup group) =>
        group is ClashWallGroup.Cut or ClashWallGroup.Skip or ClashWallGroup.Manual
            ? group
            : ClashWallGroup.Manual;

    private static Rules ReadRules(XElement? section)
    {
        if (section is null)
        {
            return new Rules([], [], ClashWallGroup.Manual);
        }

        return CreateRules(ReadPrefixes(CutElementName), ReadPrefixes(SkipElementName),
            ReadGroup(section, EmptyPrefixElementName, ClashWallGroup.Manual));

        IEnumerable<string>? ReadPrefixes(string name) =>
            section.Element(name)?.Elements(PrefixElementName).Select(element => element.Value);
    }

    private static Dictionary<ClashGroupKey, ClashWallGroup> ReadElementTypes(XElement? section)
    {
        var elementTypes = new Dictionary<ClashGroupKey, ClashWallGroup>();
        foreach (XElement element in section?.Elements(ElementTypeElementName) ?? [])
        {
            if (Enum.TryParse(element.Attribute("Host")?.Value, out ClashHostKind kind) && kind is ClashHostKind.Wall or ClashHostKind.Floor
                && Enum.TryParse(element.Attribute("Group")?.Value, out ClashWallGroup group) && ClampGroup(group) == group
                && element.Value.Length > 0)
            {
                elementTypes[new(kind, ClashWallPrefix.Extract(element.Attribute("Prefix")?.Value), element.Value)] = group;
            }
        }
        return elementTypes;
    }

    private IEnumerable<XElement> WriteElementTypes() => _elementTypes
        .OrderBy(rule => rule.Key.Kind)
        .ThenBy(rule => rule.Key.Prefix, StringComparer.Ordinal)
        .ThenBy(rule => rule.Key.ElementType, StringComparer.Ordinal)
        .Select(rule => new XElement(ElementTypeElementName,
            new XAttribute("Host", rule.Key.Kind),
            new XAttribute("Prefix", rule.Key.Prefix),
            new XAttribute("Group", rule.Value),
            rule.Key.ElementType));

    private static XElement[] WriteRules(Rules rules) =>
    [
        new XElement(CutElementName, rules.Cut.Select(prefix => new XElement(PrefixElementName, prefix))),
        new XElement(SkipElementName, rules.Skip.Select(prefix => new XElement(PrefixElementName, prefix))),
        new XElement(EmptyPrefixElementName, rules.Empty.ToString()),
    ];

    private static ClashWallGroup ReadGroup(XElement root, string elementName, ClashWallGroup fallback)
    {
        string? text = root.Element(elementName)?.Value;
        return Enum.TryParse(text, ignoreCase: true, out ClashWallGroup value) && value is ClashWallGroup.Cut or ClashWallGroup.Skip or ClashWallGroup.Manual
            ? value
            : fallback;
    }
}

internal sealed record ClashWallPrefixStats(
    string Prefix,
    string[] SampleComments,
    ClashHostKind HostKind = ClashHostKind.Wall);

internal sealed record ClashWallScanScope(
    IReadOnlyList<ClashTest> Tests,
    (string ModelName, string ModelPath, string? CentralPath) ProjectKey)
{
    public HashSet<long> LocalIds()
    {
        var ids = new HashSet<long>();
        foreach (ClashIssue issue in Tests.SelectMany(test => test.Issues))
        {
            if (!issue.IsInner)
            {
                Add(issue.FirstElement);
                Add(issue.SecondElement);
            }
        }
        return ids;

        void Add(ClashElement? element)
        {
            if (element?.MatchesProject(ProjectKey.ModelName, ProjectKey.ModelPath, ProjectKey.CentralPath) == true)
            {
                ids.Add(element.Id);
            }
        }
    }
}

internal sealed record ClashWallScanSnapshot(
    string ModelName,
    ClashWallPrefixStats[] Prefixes,
    IReadOnlyDictionary<long, (ClashHostKind Kind, string Prefix)> HostById)
{
    public IReadOnlyList<ClashTest>? SourceTests { get; init; }
    public bool IncludesListPlacement { get; init; }

    private const int MaxSampleCount = 3;

    private sealed class PrefixBucket(string prefix)
    {
        public string Prefix { get; } = prefix;
        public List<string> Samples { get; } = new(MaxSampleCount);

        public void AddSample(string mark, StringComparer order)
        {
            // Keep only the first three distinct marks in display order.
            int index = Samples.Count;
            while (index > 0 && order.Compare(mark, Samples[index - 1]) < 0)
            {
                index--;
            }
            if (index == MaxSampleCount || Samples.Contains(mark, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }
            if (Samples.Count == MaxSampleCount)
            {
                Samples.RemoveAt(MaxSampleCount - 1);
            }
            Samples.Insert(index, mark);
        }
    }

    public static ClashWallScanSnapshot Build(string modelName, IEnumerable<(long ElementId, ClashHostKind Kind, string? Comment)> elements)
    {
        int capacity = elements is ICollection<(long ElementId, ClashHostKind Kind, string? Comment)> collection ? collection.Count : 0;
        var hostById = new Dictionary<long, (ClashHostKind Kind, string Prefix)>(capacity);
        var buckets = new Dictionary<(ClashHostKind Kind, string Prefix), PrefixBucket>();
        StringComparer sampleOrder = StringComparer.CurrentCultureIgnoreCase;

        foreach ((long elementId, ClashHostKind kind, string? comment) in elements)
        {
            if (kind == ClashHostKind.None)
            {
                continue;
            }

            string prefix = ClashWallPrefix.Extract(comment);
            var key = (kind, prefix);
            if (!buckets.TryGetValue(key, out PrefixBucket? bucket))
            {
                bucket = new PrefixBucket(prefix);
                buckets[key] = bucket;
            }
            hostById[elementId] = (kind, bucket.Prefix);

            if (!string.IsNullOrEmpty(comment))
            {
                string text = comment!;
                string trimmed = char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[text.Length - 1])
                    ? text.Trim()
                    : text;
                if (trimmed.Length > 0)
                {
                    bucket.AddSample(trimmed, sampleOrder);
                }
            }
        }

        ClashWallPrefixStats[] prefixes = buckets
            .OrderBy(pair => pair.Key.Kind)
            .ThenBy(pair => pair.Key.Prefix.Length == 0 ? 1 : 0)
            .ThenBy(pair => pair.Key.Prefix, StringComparer.Ordinal)
            .Select(pair => new ClashWallPrefixStats(
                pair.Key.Prefix, pair.Value.Samples.ToArray(), pair.Key.Kind))
            .ToArray();

        return new ClashWallScanSnapshot(modelName, prefixes, hostById);
    }

    /// <summary>
    /// Counts a clash under its host. The second host of a pair gets a row in the groups window
    /// without being counted again, so the totals stay per clash.
    /// </summary>
    public static void CountClash(
        Dictionary<ClashGroupKey, int> counts,
        ClashGroupKey host,
        (ClashHostKind Kind, string Prefix)? second)
    {
        counts.TryGetValue(host, out int count);
        counts[host] = count + 1;
        if (second is { } pair)
        {
            var secondKey = new ClashGroupKey(pair.Kind, pair.Prefix);
            if (!counts.ContainsKey(secondKey))
            {
                counts[secondKey] = 0;
            }
        }
    }

    /// <summary>
    /// Type name of the linked side of a clash; empty when both sides are in the project model. A row of insulation
    /// or lining takes the type of its pipe or duct, because the opening is made for that service.
    /// </summary>
    public static string FindElementType(ClashIssue issue, (string ModelName, string ModelPath, string? CentralPath) projectKey)
    {
        ClashIssue row = issue.ServiceRow ?? issue;
        return Linked(row.FirstElement) ?? Linked(row.SecondElement) ?? "";

        string? Linked(ClashElement? element) =>
            element?.MatchesProject(projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath) != false ? null
            : element.TypeName.Length > 0 ? element.TypeName
            : ClashGroupKey.UnreadType;
    }

    /// <summary>The other side of a clash between a local basic wall and another local wall or floor.</summary>
    public static (ClashHostKind Kind, string Prefix)? FindHostPair(
        ClashIssue issue,
        (string ModelName, string ModelPath, string? CentralPath) projectKey,
        IReadOnlyDictionary<long, (ClashHostKind Kind, string Prefix)> hostById)
    {
        if (issue.FirstElement?.Id == issue.SecondElement?.Id
            || LocalHost(issue.FirstElement, projectKey, hostById) is not { } first
            || LocalHost(issue.SecondElement, projectKey, hostById) is not { } second)
        {
            return null;
        }

        // The wall is the host; with two walls the first one is.
        return first.Kind == ClashHostKind.Wall ? second
            : second.Kind == ClashHostKind.Wall ? first
            : null;
    }

    public static (ClashHostKind Kind, string Prefix)? FindHost(
        ClashIssue issue,
        (string ModelName, string ModelPath, string? CentralPath) projectKey,
        IReadOnlyDictionary<long, (ClashHostKind Kind, string Prefix)> hostById)
    {
        (ClashHostKind Kind, string Prefix)? first = LocalHost(issue.FirstElement, projectKey, hostById);
        (ClashHostKind Kind, string Prefix)? second = LocalHost(issue.SecondElement, projectKey, hostById);
        return first?.Kind != ClashHostKind.Wall && second?.Kind == ClashHostKind.Wall ? second : first ?? second;
    }

    private static (ClashHostKind Kind, string Prefix)? LocalHost(
        ClashElement? element,
        (string ModelName, string ModelPath, string? CentralPath) projectKey,
        IReadOnlyDictionary<long, (ClashHostKind Kind, string Prefix)> hostById) =>
        element is not null && element.MatchesProject(projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath)
        && hostById.TryGetValue(element.Id, out (ClashHostKind Kind, string Prefix) entry)
            ? entry
            : null;
}
