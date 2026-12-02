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
    string? RowFingerprint = null)
{
    /// <summary>True when the row has exactly the header's cells, so its status cell can be written without guessing.</summary>
    public bool HasStatusCell => RowFingerprint is not null;

    /// <summary>Set after this session wrote "Resolved" into the report file.</summary>
    public bool MarkedResolved { get; set; }

    public ClashStatus Status => MarkedResolved ? ClashStatus.Resolved : ReportStatus;

    public bool TouchesProject(string modelName, string modelPath, string? centralPath) =>
        FirstElement?.MatchesProject(modelName, modelPath, centralPath) == true
        || SecondElement?.MatchesProject(modelName, modelPath, centralPath) == true;

    /// <summary>Model files of both clashing elements; one name when they share a file.</summary>
    public string LinkFilesText => string.Join(" / ",
        new[] { FirstElement?.SourceModel, SecondElement?.SourceModel }
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct(StringComparer.OrdinalIgnoreCase));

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
