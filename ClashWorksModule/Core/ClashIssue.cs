using RevitUtils.Helpers;
using System.ComponentModel;
using System.Text.RegularExpressions;

namespace ClashWorksModule.Core;

internal sealed record ClashTest(string Name, IReadOnlyList<ClashIssue> Issues);

internal sealed record ClashElement(long Id, string? SourceModel, string? RevitPath = null, bool HasUnrecognizedPath = false)
{
    public bool MatchesProject(string modelName, string modelPath, string? centralPath)
    {
        if (HasUnrecognizedPath)
        {
            return false;
        }
        if (RevitPath is not null)
        {
            string sourcePath = RevitPath.Replace('/', '\\');
            return string.Equals(sourcePath, modelPath.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase)
                || string.Equals(sourcePath, centralPath?.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);
        }

        string? centralName = centralPath is null ? null : ClashReportReader.GetExportModelName(centralPath);
        return SourceModel is null
            || string.Equals(SourceModel, modelName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(SourceModel, centralName, StringComparison.OrdinalIgnoreCase);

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

        string? expectedName = SourceModel ?? (RevitPath is null ? null : ClashReportReader.GetExportModelName(RevitPath));
        if (string.IsNullOrWhiteSpace(expectedName))
        {
            return false;
        }

        string expectedStem = LinkFileRules.GetModelName(expectedName!);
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
    private static readonly PropertyChangedEventArgs _wallCommentPrefixChanged = new(nameof(WallCommentPrefix));
    private static readonly PropertyChangedEventArgs _wallGroupChanged = new(nameof(WallGroup));
    private static readonly PropertyChangedEventArgs _wallGroupLabelChanged = new(nameof(WallGroupLabel));
    private static readonly PropertyChangedEventArgs _wallGroupToolTipChanged = new(nameof(WallGroupToolTip));
    private bool _isLinkMissing;
    private string? _wallCommentPrefix;
    private ClashWallGroup _wallGroup;

    /// <summary>Normalized leading-letter prefix of the local basic wall's instance comment; null when not a local basic wall.</summary>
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
        ClashWallGroup.Cut => "Вырезать",
        ClashWallGroup.Skip => "Пропустить",
        ClashWallGroup.Manual => "Вручную",
        _ => "",
    };

    public string? WallGroupToolTip => _wallCommentPrefix switch
    {
        null => null,
        "" => $"Базовая стена без префикса → {WallGroupLabel}",
        var prefix => $"Префикс стены: {prefix} → {WallGroupLabel}",
    };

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

    /// <summary>True when another row stands for this one, so the list does not show it.</summary>
    public bool IsInner { get; private set; }

    /// <summary>Writes the hidden rows first: a failure leaves this row unresolved, so the next press finishes the pair.</summary>
    public bool SaveResolution(Func<ClashIssue, bool> save)
    {
        foreach (ClashIssue row in Inner.Where(row => row.OwnStatus != ClashStatus.Resolved))
        {
            if (!save(row))
            {
                return false;
            }
            row.MarkedResolved = true;
        }
        return save(this);
    }

    /// <summary>
    /// Navisworks reports a duct and its insulation or lining as separate clashes with the same wall. The rows of one
    /// test that differ only in that layer merge: the rows inside the outermost layer hide under its first row.
    /// </summary>
    /// <param name="readLayer">Host and layer of an insulation or lining element; null for any other element.</param>
    public static void MergeLayers(IReadOnlyList<ClashIssue> issues, Func<ClashElement, (long HostId, ClashLayer Layer)?> readLayer)
    {
        foreach (ClashIssue issue in issues)
        {
            issue.Inner = [];
            issue.IsInner = false;
        }

        var groups = issues
            .Where(issue => issue is { FirstElement: not null, SecondElement: not null })
            .Select(issue =>
            {
                var first = Read(issue.FirstElement!);
                var second = Read(issue.SecondElement!);
                return (Key: (issue.HasStatusCell, first.Part, second.Part), Row: (Issue: issue, Size: first.Size + second.Size));
            })
            .GroupBy(item => item.Key, item => item.Row);

        foreach (var group in groups)
        {
            // Only layers inside the outermost one are hidden: a second outermost row stays visible beside the first.
            int largest = group.Max(row => row.Size);
            ClashIssue outer = group.First(row => row.Size == largest).Issue;
            outer.Inner = group.Where(row => row.Size < largest).Select(row => row.Issue).ToArray();
            foreach (ClashIssue row in outer.Inner)
            {
                row.IsInner = true;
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
        long selectedId = firstLinked ? SecondElement.Id : FirstElement.Id;
        var resolved = new HashSet<long>();
        var stillOpen = new HashSet<long>();
        foreach (ClashIssue row in issues)
        {
            if (row.OtherEnd(linkElement) is not { } other || other.Id == selectedId || isLinked(other))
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
    private ClashElement? OtherEnd(ClashElement element)
    {
        return Matches(FirstElement) ? SecondElement : Matches(SecondElement) ? FirstElement : null;

        bool Matches(ClashElement? candidate) => candidate is not null && candidate.Id == element.Id
            && candidate.HasUnrecognizedPath == element.HasUnrecognizedPath
            && string.Equals(NormalizeLinkKey(candidate), NormalizeLinkKey(element), StringComparison.OrdinalIgnoreCase);
    }

    public ClashListPlacement ListPlacement { get; set; } = ClashListPlacement.Pending;

    public int ListOrder { get; set; }

    // WPF tracks selected rows by hash while their placement and resolution status can change.
    public override int GetHashCode() => (Name, Group, RowFingerprint).GetHashCode();

    /// <summary>Last run of digits in the name ("Конфликт177" → 177, "Конфликт12 копия 2" → 2) for the list column; null when the name has none.</summary>
    public int? Number =>
        int.TryParse(Regex.Match(Name, "[0-9]+", RegexOptions.RightToLeft).Value, out int number)
            ? number : null;

    public bool TouchesProject(string modelName, string modelPath, string? centralPath) =>
        FirstElement?.MatchesProject(modelName, modelPath, centralPath) == true
        || SecondElement?.MatchesProject(modelName, modelPath, centralPath) == true;

    /// <summary>Model file of the link this clash needs; empty when both elements are in the active project. Set on import.</summary>
    public string LinkFile { get; set; } = "";

    public string FindLinkFile(string modelName, string modelPath, string? centralPath) =>
        new[] { FirstElement, SecondElement }
            .FirstOrDefault(item => item is { SourceModel: not null } && !item.MatchesProject(modelName, modelPath, centralPath))
            ?.SourceModel ?? "";

    /// <summary>
    /// The link models the active project's clashes need, one group per model (path or name, ignoring case),
    /// holding every distinct report element from it; the first element stands for the model.
    /// </summary>
    public static ClashElement[][] FindLinkElements(IEnumerable<ClashIssue> issues, string modelName, string modelPath, string? centralPath) =>
        issues.Where(issue => issue.TouchesProject(modelName, modelPath, centralPath))
            .SelectMany(issue => new[] { issue.FirstElement, issue.SecondElement })
            .Select(item => (Element: item, Key: GetLinkKey(item, modelName, modelPath, centralPath)))
            .Where(item => item.Key is not null)
            .GroupBy(item => item.Key!, item => item.Element!, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.GroupBy(element => element.Id).Select(elements => elements.First()).ToArray())
            .ToArray();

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

    private static string? NormalizeLinkKey(ClashElement? element) =>
        (element?.RevitPath ?? element?.SourceModel)?.Replace('/', '\\');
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
