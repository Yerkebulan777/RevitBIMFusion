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

    public ClashStatus Status => MarkedResolved ? ClashStatus.Resolved : ReportStatus;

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

    public string StatusText => Status switch
    {
        ClashStatus.New => "Новая",
        ClashStatus.Active => "Активная",
        ClashStatus.Reviewed => "Проверена",
        ClashStatus.Approved => "Утверждена",
        ClashStatus.Resolved => "Решена",
        _ => "Не указан",
    };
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
