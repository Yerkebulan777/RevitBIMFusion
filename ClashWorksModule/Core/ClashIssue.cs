using RevitUtils.Helpers;
using System.ComponentModel;

namespace ClashWorksModule.Core;

internal sealed record ClashTest(string Name, IReadOnlyList<ClashIssue> Issues);

internal sealed record ClashElement(long Id, string? SourceModel, string? RevitPath = null, bool HasUnrecognizedPath = false, string TypeName = "")
{
    public bool MatchesProject(string modelName, string modelPath, string? centralPath)
    {
        if (HasUnrecognizedPath)
        {
            return false;
        }
        if (RevitPath is not null)
        {
            return OwnPath(RevitPath, modelPath, centralPath) is not null;
        }

        return SourceModel is null
            || string.Equals(SourceModel, modelName, StringComparison.OrdinalIgnoreCase)
            || (centralPath is not null && ClashReportReader.IsExportModel(centralPath, SourceModel));
    }

    public bool MatchesLink(string modelName, string modelPath, string? centralPath, string? typeName = null)
    {
        if (HasUnrecognizedPath || (SourceModel is null && RevitPath is null))
        {
            return false;
        }
        if (MatchesProject(modelName, modelPath, centralPath))
        {
            return true;
        }

        // A full disk path is binding: a same-name model from another folder is not this link.
        if ((RevitPath is not null && LinkFileRules.IsDiskPath(RevitPath)) || string.IsNullOrWhiteSpace(SourceModel))
        {
            return false;
        }

        string expectedStem = LinkFileRules.GetModelName(SourceModel!);
        if (expectedStem.Length == 0)
        {
            return false;
        }

        return SameModelName(expectedStem, modelName)
            || SameModelName(expectedStem, modelPath)
            || SameModelName(expectedStem, centralPath)
            || SameModelName(expectedStem, typeName);

        static bool SameModelName(string expectedStem, string? candidate) =>
            !string.IsNullOrWhiteSpace(candidate)
            && string.Equals(expectedStem, LinkFileRules.GetModelName(candidate!), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The open model's own spelling of <paramref name="path"/> (local or central), or null for another file.</summary>
    internal static string? OwnPath(string path, string modelPath, string? centralPath) =>
        LinkFileRules.SamePath(path, modelPath) ? modelPath
        : centralPath is not null && LinkFileRules.SamePath(path, centralPath) ? centralPath
        : null;
}

internal sealed record ClashIssue(
    string Name,
    string Group,
    ClashStatus ReportStatus,
    string Comment,
    ClashElement? FirstElement,
    ClashElement? SecondElement,
    string? ImagePath,
    string FirstElementName = "",
    string SecondElementName = "",
    string? RowFingerprint = null,
    (double X, double Y, double Z)? PointMeters = null) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private static readonly PropertyChangedEventArgs _isLinkMissingChanged = new(nameof(IsLinkMissing));
    private static readonly PropertyChangedEventArgs _hostKindChanged = new(nameof(HostKind));
    private static readonly PropertyChangedEventArgs _wallCommentPrefixChanged = new(nameof(WallCommentPrefix));
    private static readonly PropertyChangedEventArgs _wallGroupChanged = new(nameof(WallGroup));
    private static readonly PropertyChangedEventArgs _wallGroupLabelChanged = new(nameof(WallGroupLabel));
    private static readonly PropertyChangedEventArgs _wallGroupToolTipChanged = new(nameof(WallGroupToolTip));
    private bool _isLinkMissing;
    private ClashHostKind _hostKind;
    private string? _wallCommentPrefix;
    private ClashWallGroup _wallGroup;

    /// <summary>Kind of local host (basic wall or floor) for this clash; None for other elements.</summary>
    public ClashHostKind HostKind
    {
        get => _hostKind;
        set
        {
            if (_hostKind == value)
            {
                return;
            }

            _hostKind = value;
            PropertyChanged?.Invoke(this, _hostKindChanged);
            PropertyChanged?.Invoke(this, _wallGroupToolTipChanged);
        }
    }

    /// <summary>Normalized prefix of the instance mark, or null without a local basic wall or floor.</summary>
    public string? WallCommentPrefix
    {
        get => _wallCommentPrefix;
        set
        {
            if (string.Equals(_wallCommentPrefix, value, StringComparison.Ordinal))
            {
                return;
            }

            _wallCommentPrefix = value;
            PropertyChanged?.Invoke(this, _wallCommentPrefixChanged);
            PropertyChanged?.Invoke(this, _wallGroupToolTipChanged);
        }
    }

    /// <summary>Revit type name of the linked element from the report; empty for a clash inside the project model.</summary>
    public string ElementTypeName { get; set; } = "";

    public ClashGroupKey GroupKey => new(HostKind, WallCommentPrefix ?? "", ElementTypeName);

    /// <summary>
    /// The second host of a clash between a local basic wall and another local wall or floor;
    /// <see cref="ClashHostKind.None"/> otherwise.
    /// </summary>
    public ClashHostKind SecondHostKind { get; set; }

    public string? SecondHostPrefix { get; set; }

    public ClashWallGroup SecondHostGroup { get; set; }

    // A host pair lies inside the project model, so only the prefix decides.
    public ClashGroupKey SecondGroupKey => new(SecondHostKind, SecondHostPrefix ?? "");

    public bool IsHostPair => SecondHostKind != ClashHostKind.None;

    /// <summary>Assigned wall group for a clash against a local basic wall.</summary>
    public ClashWallGroup WallGroup
    {
        get => _wallGroup;
        set
        {
            if (_wallGroup == value)
            {
                return;
            }

            _wallGroup = value;
            PropertyChanged?.Invoke(this, _wallGroupChanged);
            PropertyChanged?.Invoke(this, _wallGroupLabelChanged);
            PropertyChanged?.Invoke(this, _wallGroupToolTipChanged);
        }
    }

    public string WallGroupLabel => _wallGroup switch
    {
        ClashWallGroup.Cut => "Авто",
        ClashWallGroup.Skip => "Пропустить",
        ClashWallGroup.Manual => "Вручную",
        _ => "",
    };

    public string? WallGroupToolTip => (_hostKind, _wallCommentPrefix) switch
    {
        (_, null) => null,
        (ClashHostKind.Floor, "") => $"Перекрытие без префикса{ElementTypeText} → {WallGroupLabel}",
        (ClashHostKind.Floor, var prefix) => $"Префикс перекрытия: {prefix}{ElementTypeText} → {WallGroupLabel}",
        (_, "") => $"Базовая стена без префикса{ElementTypeText} → {WallGroupLabel}",
        (_, var prefix) => $"Префикс стены: {prefix}{ElementTypeText} → {WallGroupLabel}",
    };

    private string ElementTypeText => ElementTypeName.Length == 0 ? "" : $", тип элемента: {ElementTypeName}";

    /// <summary>True after link resolution confirmed that a link model this clash needs could not be found or placed.</summary>
    public bool IsLinkMissing
    {
        get => _isLinkMissing;
        set
        {
            if (_isLinkMissing == value)
            {
                return;
            }

            _isLinkMissing = value;
            PropertyChanged?.Invoke(this, _isLinkMissingChanged);
        }
    }

    /// <summary>True when the row has exactly the header's cells, so its status cell can be written without guessing.</summary>
    public bool HasStatusCell => RowFingerprint is not null;

    /// <summary>The status this session wrote into the report file; null when the report's own status still holds.</summary>
    public ClashStatus? MarkedStatus { get; set; }

    public bool MarkedResolved
    {
        get => MarkedStatus == ClashStatus.Resolved;
        set => MarkedStatus = value ? ClashStatus.Resolved : null;
    }

    /// <summary>The status of this row alone; <see cref="Status"/> also counts the hidden layers under it.</summary>
    public ClashStatus OwnStatus => MarkedStatus ?? ReportStatus;

    /// <summary>An active, reviewed or approved clash, hidden layers included, gets neither an opening nor a task.</summary>
    public bool BlocksPlacement => Status is ClashStatus.Active or ClashStatus.Reviewed or ClashStatus.Approved
        || Inner.Any(row => row.BlocksPlacement);

    /// <summary>A review decision on this row or a hidden layer, which an active mark would erase.</summary>
    public bool HasReviewDecision => Status is ClashStatus.Reviewed or ClashStatus.Approved
        || Inner.Any(row => row.HasReviewDecision);

    // A merged row is resolved only when every row behind it is, so a half-written pair stays in work.
    public ClashStatus Status => OwnStatus == ClashStatus.Resolved
        ? Inner.FirstOrDefault(row => row.OwnStatus != ClashStatus.Resolved)?.OwnStatus ?? ClashStatus.Resolved
        : OwnStatus;

    /// <summary>Rows of the same clash against a smaller layer of the same service; resolved together with this one.</summary>
    public IReadOnlyList<ClashIssue> Inner { get; private set; } = [];

    /// <summary>The hidden layers and this row, in the order they are written to the report.</summary>
    public IEnumerable<ClashIssue> WithInner() => Inner.Concat(new[] { this });

    /// <summary>The row of the pipe or duct itself when this row is its insulation or lining; null otherwise.</summary>
    public ClashIssue? ServiceRow { get; private set; }

    /// <summary>True when another row stands for this one, so the list does not show it.</summary>
    public bool IsInner { get; private set; }

    /// <summary>
    /// Navisworks reports a duct and its insulation or lining as separate clashes with the same wall. The rows of one
    /// test that differ only in that layer merge: the rows inside the outermost layer hide under its first row.
    /// </summary>
    /// <param name="readLayer">Host and layer of an insulation or lining element; null for any other element.</param>
    public static void MergeLayers(IReadOnlyList<ClashIssue> issues, Func<ClashElement, (long HostId, ClashLayer Layer)?> readLayer)
    {
        var groups = new Dictionary<(bool HasStatusCell, (string?, long) First, (string?, long) Second), List<(ClashIssue Issue, int Size)>>();
        foreach (ClashIssue issue in issues)
        {
            issue.Inner = [];
            issue.IsInner = false;
            issue.ServiceRow = null;
            if (issue.FirstElement is not { } firstElement || issue.SecondElement is not { } secondElement)
            {
                continue;
            }

            var first = Read(firstElement);
            var second = Read(secondElement);
            var key = (issue.HasStatusCell, first.Part, second.Part);
            if (!groups.TryGetValue(key, out List<(ClashIssue Issue, int Size)>? group))
            {
                group = [];
                groups.Add(key, group);
            }
            group.Add((issue, first.Size + second.Size));
        }

        foreach (List<(ClashIssue Issue, int Size)> group in groups.Values)
        {
            if (group.Count <= 1)
            {
                continue;
            }

            ClashIssue? service = group.FirstOrDefault(row => row.Size == 2 * (int)ClashLayer.Body).Issue;
            foreach ((ClashIssue issue, _) in group)
            {
                issue.ServiceRow = ReferenceEquals(issue, service) ? null : service;
            }

            // Only layers inside the outermost one are hidden: a second outermost row stays visible beside the first.
            int largest = group[0].Size;
            ClashIssue outer = group[0].Issue;
            for (int i = 1; i < group.Count; i++)
            {
                if (group[i].Size > largest)
                {
                    largest = group[i].Size;
                    outer = group[i].Issue;
                }
            }

            var inner = new List<ClashIssue>();
            foreach ((ClashIssue issue, int size) in group)
            {
                if (size < largest)
                {
                    issue.IsInner = true;
                    inner.Add(issue);
                }
            }
            if (inner.Count > 0)
            {
                outer.Inner = inner.ToArray();
            }
        }

        ((string?, long) Part, int Size) Read(ClashElement item)
        {
            (long HostId, ClashLayer Layer) layer = readLayer(item) ?? (item.Id, ClashLayer.Body);
            return (((item.RevitPath ?? item.SourceModel)?.ToUpperInvariant(), layer.HostId), (int)layer.Layer);
        }
    }

    /// <summary>Exclude a local neighbour only when every row for this linked element is resolved.</summary>
    public long[] ResolvedNeighbourIds(ClashIssue[] issues, Func<ClashElement, bool> isLinked)
    {
        if (FirstElement is null || SecondElement is null)
        {
            return [];
        }

        bool firstLinked = isLinked(FirstElement);
        if (firstLinked == isLinked(SecondElement))
        {
            return [];
        }

        ClashElement linkElement = firstLinked ? FirstElement : SecondElement;
        string? linkKey = NormalizeLinkKey(linkElement);
        long selectedId = firstLinked ? SecondElement.Id : FirstElement.Id;
        var resolved = new HashSet<long>();
        var stillOpen = new HashSet<long>();
        foreach (ClashIssue row in issues)
        {
            if (row.OtherEnd(linkElement, linkKey) is not { } other || other.Id == selectedId || isLinked(other))
            {
                continue;
            }

            if (row.Status == ClashStatus.Resolved)
            {
                resolved.Add(other.Id);
            }
            else
            {
                stillOpen.Add(other.Id);
            }
        }

        resolved.ExceptWith(stillOpen);
        return resolved.ToArray();
    }

    // The element of this row paired with <paramref name="element"/>, or null when the row does not contain it.
    private ClashElement? OtherEnd(ClashElement element, string? elementKey)
    {
        return Matches(FirstElement) ? SecondElement : Matches(SecondElement) ? FirstElement : null;

        bool Matches(ClashElement? candidate) => candidate is not null && candidate.Id == element.Id
            && candidate.HasUnrecognizedPath == element.HasUnrecognizedPath
            && string.Equals(NormalizeLinkKey(candidate), elementKey, StringComparison.OrdinalIgnoreCase);
    }

    public ClashListPlacement ListPlacement { get; set; } = ClashListPlacement.Pending;

    public int ListOrder { get; set; }

    // WPF tracks selected rows by hash while their placement and resolution status can change.
    // RowFingerprint is left out: it holds the whole report row and would be hashed again on every lookup.
    public override int GetHashCode() => (Name, Group).GetHashCode();

    /// <summary>Last run of digits in the name ("Конфликт177" → 177, "Конфликт12 копия 2" → 2) for the list column; null when the name has none.</summary>
    public int? Number
    {
        get
        {
            int end = Name.Length - 1;
            while (end >= 0 && (uint)(Name[end] - '0') > 9)
            {
                end--;
            }
            if (end < 0)
            {
                return null;
            }

            int start = end;
            while (start > 0 && (uint)(Name[start - 1] - '0') <= 9)
            {
                start--;
            }

            int value = 0;
            for (int i = start; i <= end; i++)
            {
                int digit = Name[i] - '0';
                if (value > (int.MaxValue - digit) / 10)
                {
                    return null;
                }
                value = value * 10 + digit;
            }
            return value;
        }
    }

    /// <summary>
    /// Gives the elements of the open model the model's own spelling of its path, so later checks compare equal strings
    /// and do not ask for a share name again. A report built from a copy of the model names the copy's path, which would
    /// turn every element into a link element: when no element's path is the open model, the path is forgotten for
    /// elements with its name.
    /// </summary>
    public static IReadOnlyList<ClashTest> ResolveHostPaths(IReadOnlyList<ClashTest> tests, string modelName, string modelPath, string? centralPath)
    {
        var issues = tests.SelectMany(test => test.Issues);
        var paths = issues.SelectMany(issue => new[] { issue.FirstElement?.RevitPath, issue.SecondElement?.RevitPath });
        // Asked once a path, as it may take a share lookup.
        var spellings = paths.OfType<string>().Distinct().ToDictionary(path => path, path => ClashElement.OwnPath(path, modelPath, centralPath));
        bool pathKnown = spellings.Values.Any(own => own is not null);

        ClashElement? Resolve(ClashElement? element)
        {
            if (element?.RevitPath is not { } path)
            {
                return element;
            }
            if (pathKnown)
            {
                return spellings[path] is { } own ? element with { RevitPath = own } : element;
            }
            ClashElement byName = element with { RevitPath = null };
            return byName.MatchesProject(modelName, modelPath, centralPath) ? byName : element;
        }

        return tests.Select(test => test with
        {
            Issues = test.Issues.Select(issue => issue with
            {
                FirstElement = Resolve(issue.FirstElement),
                SecondElement = Resolve(issue.SecondElement),
            }).ToArray(),
        }).ToArray();
    }

    public bool TouchesProject(string modelName, string modelPath, string? centralPath) =>
        FirstElement?.MatchesProject(modelName, modelPath, centralPath) == true
        || SecondElement?.MatchesProject(modelName, modelPath, centralPath) == true;

    /// <summary>Model file of the link this clash needs; empty when both elements are in the active project. Set on import.</summary>
    public string LinkFile { get; set; } = "";

    public string FindLinkFile(string modelName, string modelPath, string? centralPath)
    {
        if (FirstElement is { SourceModel: not null } first && !first.MatchesProject(modelName, modelPath, centralPath))
        {
            return first.SourceModel;
        }
        if (SecondElement is { SourceModel: not null } second && !second.MatchesProject(modelName, modelPath, centralPath))
        {
            return second.SourceModel;
        }
        return "";
    }

    /// <summary>
    /// The link models the active project's clashes need, one group per model (path or name, ignoring case),
    /// holding every distinct report element from it; the first element stands for the model.
    /// </summary>
    public static ClashElement[][] FindLinkElements(IEnumerable<ClashIssue> issues, string modelName, string modelPath, string? centralPath)
    {
        var groups = new Dictionary<string, (HashSet<long> Ids, List<ClashElement> Elements)>(StringComparer.OrdinalIgnoreCase);
        foreach (ClashIssue issue in issues)
        {
            if (!issue.TouchesProject(modelName, modelPath, centralPath))
            {
                continue;
            }

            AddIfLink(issue.FirstElement);
            AddIfLink(issue.SecondElement);
        }

        var result = new ClashElement[groups.Count][];
        int index = 0;
        foreach ((_, List<ClashElement> elements) in groups.Values)
        {
            result[index++] = elements.ToArray();
        }
        return result;

        void AddIfLink(ClashElement? item)
        {
            if (GetLinkKey(item, modelName, modelPath, centralPath) is not { } key)
            {
                return;
            }

            if (!groups.TryGetValue(key, out (HashSet<long> Ids, List<ClashElement> Elements) group))
            {
                group = (new HashSet<long>(), new List<ClashElement>());
                groups.Add(key, group);
            }
            if (group.Ids.Add(item!.Id))
            {
                group.Elements.Add(item);
            }
        }
    }

    /// <summary>Normalizes link model keys (Revit path or model name) for case-insensitive lookup.</summary>
    public static HashSet<string> LinkKeys(IEnumerable<ClashElement> elements) =>
        new(elements.Select(NormalizeLinkKey).OfType<string>(), StringComparer.OrdinalIgnoreCase);

    /// <summary>True when either element outside the active project comes from one of the link keys.</summary>
    public bool UsesAnyLink(ISet<string> linkKeys, string modelName, string modelPath, string? centralPath) =>
        (GetLinkKey(FirstElement, modelName, modelPath, centralPath) is { } first && linkKeys.Contains(first))
        || (GetLinkKey(SecondElement, modelName, modelPath, centralPath) is { } second && linkKeys.Contains(second));

    private static string? GetLinkKey(ClashElement? element, string modelName, string modelPath, string? centralPath) =>
        element is not null && !element.MatchesProject(modelName, modelPath, centralPath)
            ? NormalizeLinkKey(element)
            : null;

    private static string? NormalizeLinkKey(ClashElement? element)
    {
        string? raw = element?.RevitPath ?? element?.SourceModel;
        return raw is null ? null : LinkFileRules.NormalizePath(raw);
    }
}

/// <summary>Layers of one service from the inside out; the values are compared.</summary>
internal enum ClashLayer
{
    Lining,
    Body,
    Insulation,
}

internal enum ClashStatus
{
    Unknown,
    New,
    Active,
    Reviewed,
    Approved,
    Resolved,
}
