namespace ClashWorksModule.Core;

internal sealed record ClashTest(string Name, IReadOnlyList<ClashIssue> Issues);

internal sealed record ClashElement(long Id, string? SourceModel);

internal sealed record ClashIssue(
    string Name,
    string Group,
    ClashStatus ReportStatus,
    string Comment,
    ClashElement? FirstElement,
    ClashElement? SecondElement,
    string? ImagePath)
{
    public bool LocallyResolved { get; set; }

    public ClashStatus Status => LocallyResolved ? ClashStatus.Resolved : ReportStatus;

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
