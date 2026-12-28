using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashReviewSessionTests
{
    private const string Project = "project";
    private const string Original = "plan";
    private const string Preview = "review";

    private readonly ClashReviewSession<string, string> _session = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BlockedResolutionShowsZoneAgainAndRequiresFreshZoom(bool zoomed)
    {
        ClashIssue issue = CreateIssue("Clash 155");
        Focus(issue, Original);
        Focus(issue, Preview);
        Assert.True(_session.CanResolve(Project, issue));

        string shown = _session.Show<ClashFocusMode>(Project, new(Preview, issue, ForceZone: true),
            mode => (Preview, mode), mode => (zoomed, mode.ToString()));

        Assert.Equal(nameof(ClashFocusMode.ClashZone), shown);
        Assert.Equal(zoomed, _session.WasZoneZoomed(Project, issue));
        Assert.Equal(zoomed, _session.CanResolve(Project, issue));
        Assert.Equal(ClashStatus.Active, issue.Status);
    }

    [Fact]
    public void SuccessfulFocusAlternatesModesWhileReviewingTheSameRow()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Assert.Equal(ClashFocusMode.LocalElement, Focus(issue, Original));
        Assert.Equal(ClashFocusMode.ClashZone, Focus(issue, Preview));
        Assert.Equal(ClashFocusMode.LocalElement, Focus(issue, Preview));
        Assert.Equal(ClashFocusMode.LocalElement, Focus(CreateIssue("Clash 2"), Preview));
    }

    [Fact]
    public void VerifiedClearRowCanBeResolvedBeforeAnyZoom()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        _session.SetClearIssue(Project, issue);

        Assert.True(_session.CanResolve(Project, issue));
        Assert.False(_session.WasZoneZoomed(Project, issue));
        Assert.False(_session.CanResolve("other project", issue));
        Assert.False(_session.CanResolve(Project, issue with { }));
        Assert.False(_session.TryResolve(Project, issue, () => false));
        Assert.True(_session.TryResolve(Project, issue, () => true));
        Assert.Equal(ClashStatus.Resolved, issue.Status);
        Assert.False(_session.HasPendingClear(Project));
    }

    [Fact]
    public void VerifiedRowDoesNotClearAnotherRowsHighlight()
    {
        ClashIssue shown = CreateIssue("Clash 1");
        ClashIssue verified = CreateIssue("Clash 2");
        Focus(shown, Original);
        Focus(shown, Preview);
        _session.SetClearIssue(Project, verified);

        Assert.True(_session.TryResolve(Project, verified, () => true));
        Assert.False(_session.HasPendingClear(Project));
        Assert.True(_session.WasZoneZoomed(Project, shown));
        Assert.False(_session.WasZoneZoomed(Project, verified));
    }

    [Fact]
    public void ClosingProjectForgetsVerificationEvenWithoutAReviewView()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        _session.SetClearIssue(Project, issue);
        Assert.Equal(Project, Assert.Single(_session.RemoveClosedProjects(project => project == Project)));
        Assert.False(_session.CanResolve(Project, issue));
    }

    [Fact]
    public void ClearPreviewAppliesOnlyToTheCheckedRowUntilReplacedOrInvalidated()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        _session.SetClearIssue(Project, issue);
        Assert.True(_session.CanResolve(Project, issue));
        Assert.False(_session.WasZoneZoomed(Project, issue));

        _session.SetClearIssue(Project, null);
        Assert.False(_session.CanResolve(Project, issue));

        _session.SetClearIssue(Project, issue);
        Focus(CreateIssue("Clash 2"), Preview);
        Assert.False(_session.CanResolve(Project, issue));

        _session.SetClearIssue(Project, issue);
        _session.InvalidateFocus(Project);
        Assert.False(_session.CanResolve(Project, issue));
    }

    [Fact]
    public void CorrectionsAreAllowedOnlyAtTheClashZoneZoom()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        Assert.False(_session.CanResolve(Project, issue));
        Assert.False(_session.WasZoneZoomed(Project, issue));

        Focus(issue, Preview);
        Assert.True(_session.CanResolve(Project, issue));
        Assert.True(_session.WasZoneZoomed(Project, issue));

        Focus(issue, Preview);
        Assert.False(_session.CanResolve(Project, issue));
        Assert.False(_session.WasZoneZoomed(Project, issue));
    }

    [Fact]
    public void FailedZoomInvalidatesThePreviouslyShownRow()
    {
        ClashIssue first = CreateIssue("Clash 1");
        ClashIssue second = CreateIssue("Clash 2");
        Focus(first, Original);
        Focus(first, Preview);
        Assert.True(_session.CanResolve(Project, first));

        Focus(second, Preview, zoomed: false);

        Assert.False(_session.CanResolve(Project, first));
        Assert.False(_session.CanResolve(Project, second));
        Assert.False(_session.TryResolve(Project, first, () => throw new InvalidOperationException("Unexpected write")));
    }

    [Fact]
    public void InvalidatingFocusRevokesResolution()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        Focus(issue, Preview);
        Assert.True(_session.CanResolve(Project, issue));

        _session.InvalidateFocus(Project);

        Assert.False(_session.CanResolve(Project, issue));
        Assert.Equal(ClashFocusMode.LocalElement, Focus(issue, Preview));
        Focus(issue, Preview);
        Assert.True(_session.TryResolve(Project, issue, () => true));
    }

    [Fact]
    public void ResolutionRequiresAZoomedWritableRowWhateverViewIsActive()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Assert.False(_session.TryResolve(Project, issue, () => throw new InvalidOperationException("Unexpected write")));

        // The session is not told which view is active: leaving the review view cannot revoke the zoom.
        Focus(issue, Original);
        Focus(issue, Preview);
        Assert.True(_session.CanResolve(Project, issue));
        Assert.True(_session.WasZoneZoomed(Project, issue));
        Assert.False(_session.CanResolve("other project", issue));

        ClashIssue readOnly = issue with { RowFingerprint = null };
        Focus(readOnly, Preview);
        Assert.False(_session.TryResolve(Project, readOnly, () => throw new InvalidOperationException("Unexpected write")));
    }

    [Fact]
    public void WhyNotResolvableNamesTheFirstBlockedCondition()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Assert.Equal("the clash was not zoomed to", _session.WhyNotResolvable(Project, issue));

        Focus(issue, Original);
        Focus(issue, Preview);
        Assert.Null(_session.WhyNotResolvable(Project, issue));
        Assert.Equal("already resolved", _session.WhyNotResolvable(Project, issue with { ReportStatus = ClashStatus.Resolved }));
        Assert.Equal("the report row has no status cell of its own", _session.WhyNotResolvable(Project, issue with { RowFingerprint = null }));

        // The failed zoom leaves no row shown: the earlier one is invalidated with it.
        ClashIssue failed = CreateIssue("Clash 2");
        Focus(failed, Preview, zoomed: false);
        Assert.Equal("the zoom to the clash failed", _session.WhyNotResolvable(Project, issue));
        Assert.Equal("the clash was not zoomed to", _session.WhyNotResolvable(Project, failed));
    }

    [Fact]
    public void ResolutionWaitsForTheWrite()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        Focus(issue, Preview);

        Assert.False(_session.TryResolve(Project, issue, () => false));
        Assert.Equal(ClashStatus.Active, issue.Status);
        Assert.True(_session.CanResolve(Project, issue));

        Assert.True(_session.TryResolve(Project, issue, () =>
        {
            Assert.Equal(ClashStatus.Active, issue.Status);
            return true;
        }));
        Assert.Equal(ClashStatus.Resolved, issue.Status);

        Assert.False(_session.TryTakePendingClear("other project", out _));
        Assert.True(_session.HasPendingClear(Project));
        Assert.True(_session.TryTakePendingClear(Project, out string? view));
        Assert.Equal(Preview, view);
        Assert.False(_session.TryTakePendingClear(Project, out _));
    }

    [Fact]
    public void NumberIsTheLastRunOfDigitsInTheName()
    {
        Assert.Equal(177, CreateIssue("Конфликт177").Number);
        Assert.Equal(1, CreateIssue("Clash 1").Number);
        Assert.Equal(2, CreateIssue("Конфликт12 копия 2").Number);
        Assert.Equal(7, CreateIssue("Конфликт007").Number);
        Assert.Equal(int.MaxValue, CreateIssue($"Конфликт{int.MaxValue}").Number);
        Assert.Null(CreateIssue("Конфликт9999999999999").Number);
        Assert.Null(CreateIssue("Конфликт").Number);
        Assert.Null(CreateIssue("").Number);
    }

    private ClashFocusMode Focus(ClashIssue issue, string activeView, bool zoomed = true)
    {
        ClashFocusMode mode = default;
        _session.Show<string>(Project, new(activeView, issue),
            plan =>
            {
                mode = plan;
                return (Preview, Preview);
            },
            _ => (zoomed, ""));
        return mode;
    }

    private static ClashIssue CreateIssue(string name) =>
        new(name, "", ClashStatus.Active, "", null, null, null, RowFingerprint: name);
}
