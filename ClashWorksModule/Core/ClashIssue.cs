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
    (double X, double Y, double Z)? PointMeters = null)
{
    /// <summary>True when the row has exactly the header's cells, so its status cell can be written without guessing.</summary>
    public bool HasStatusCell => RowFingerprint is not null;

    /// <summary>Set after this session wrote "Resolved" into the report file.</summary>
    public bool MarkedResolved { get; set; }

    private ClashStatus OwnStatus => MarkedResolved ? ClashStatus.Resolved : ReportStatus;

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
    /// test that differ only in that layer become one: the outermost row is shown and carries the others.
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
            .GroupBy(item => item.Key, item => item.Row)
            .Where(group => group.Count() > 1);

        foreach (var group in groups)
        {
            (ClashIssue Issue, int Size)[] rows = group.ToArray();
            if (PickOuter(rows) is not { } outer)
            {
                continue;
            }

            outer.Inner = rows.Select(row => row.Issue).Where(row => !ReferenceEquals(row, outer)).ToArray();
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

    /// <summary>The row that stands for the whole group in the list; null leaves every row of the group visible.</summary>
    /// <param name="rows">Two or more rows of one clash; the larger the size, the further out the layer.</param>
    private static ClashIssue? PickOuter(IReadOnlyList<(ClashIssue Issue, int Size)> rows)
    {
        int largest = rows.Max(row => row.Size);
        (ClashIssue Issue, int Size)[] outer = rows.Where(row => row.Size == largest).ToArray();
        // Hiding one of two equal rows could write a status for a clash the user never saw.
        return outer.Length == 1 ? outer[0].Issue : null;
    }

    public ClashListPlacement ListPlacement { get; set; } = ClashListPlacement.Missing;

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
            .OfType<ClashElement>()
            .Where(item => (item.RevitPath ?? item.SourceModel) is not null && !item.MatchesProject(modelName, modelPath, centralPath))
            .GroupBy(item => item.RevitPath ?? item.SourceModel, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Distinct().ToArray())
            .ToArray();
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
