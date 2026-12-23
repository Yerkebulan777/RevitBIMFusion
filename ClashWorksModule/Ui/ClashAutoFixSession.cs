using ClashWorksModule.Core;

namespace ClashWorksModule.Ui;

/// <summary>One run of the batch auto-fix: its clashes in order, what was decided for them, and where the run is.</summary>
internal sealed class ClashAutoFixSession(
    IReadOnlyList<ClashIssue> candidates,
    string reportPath,
    IReadOnlyList<ClashTest> reportTests,
    ClashOpeningSettings settings,
    ClashWallGroupSettings wallGroupSettings)
{
    public IReadOnlyList<ClashIssue> Candidates { get; } = candidates;
    public string ReportPath { get; } = reportPath;
    public IReadOnlyList<ClashTest> ReportTests { get; } = reportTests;
    public ClashOpeningSettings Settings { get; } = settings;
    public ClashWallGroupSettings WallGroupSettings { get; } = wallGroupSettings;
    public ClashAutoFixSummary Summary { get; } = new(candidates.Count);
    public List<ClashIssue> ToResolve { get; } = [];
    public List<ClashIssue> ToActivate { get; } = [];
    public int CurrentIndex { get; set; }
    public bool HasRaisedStep { get; set; }
    public bool CancelRequested { get; set; }
    public bool StoppedByDocumentChange { get; set; }
}
