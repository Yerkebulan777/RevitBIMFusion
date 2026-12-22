using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashReviewSessionTests
{
    private const string Project = "project";
    private const string Original = "plan";
    private const string Preview = "review";

    private readonly ClashReviewSession<string, string> _session = new();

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
    public void InvalidatingFocusRevokesResolutionAndPreservesTheOriginalView()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original, selection: ["wall"]);
        Focus(issue, Preview);
        Assert.True(_session.CanResolve(Project, issue));

        _session.InvalidateFocus(Project);

        Assert.False(_session.CanResolve(Project, issue));
        Assert.Equal(ClashFocusMode.LocalElement, Focus(issue, Preview));
        Focus(issue, Preview);
        Assert.True(_session.TryResolve(Project, issue, () => true));
        Assert.True(_session.TryRestore(Project, Preview, (_, original) =>
        {
            Assert.NotNull(original);
            Assert.Equal(Original, original.Id);
            Assert.Equal(["wall"], original.Selection);
        }));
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
    public void ResolutionWaitsForTheWriteAndRestoresTheOriginalSelection()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original, selection: ["wall", "duct"]);
        Focus(issue, Preview, selection: ["wall"]);

        Assert.False(_session.TryResolve(Project, issue, () => false));
        Assert.Equal(ClashStatus.Active, issue.Status);
        Assert.False(_session.HasPendingRestore(Project));
        Assert.True(_session.CanResolve(Project, issue));

        Assert.True(_session.TryResolve(Project, issue, () =>
        {
            Assert.Equal(ClashStatus.Active, issue.Status);
            Assert.False(_session.HasPendingRestore(Project));
            return true;
        }));
        Assert.Equal(ClashStatus.Resolved, issue.Status);
        Assert.True(_session.HasPendingRestore(Project));
        Assert.False(_session.TryRestore("other project", Preview, (_, _) => throw new InvalidOperationException("Unexpected restore")));

        bool restored = false;
        Assert.True(_session.TryRestore(Project, Preview, (view, original) =>
        {
            restored = true;
            Assert.Equal(Preview, view);
            Assert.NotNull(original);
            Assert.Equal(Original, original.Id);
            Assert.Equal(new[] { "wall", "duct" }, original.Selection);
        }));
        Assert.True(restored);
        Assert.False(_session.HasPendingRestore(Project));
    }

    [Fact]
    public void AFailedRestoreIsNotRetried()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        Focus(issue, Preview);
        Assert.True(_session.TryResolve(Project, issue, () => true));

        Assert.Throws<InvalidOperationException>(() =>
            _session.TryRestore(Project, Preview, (_, _) => throw new InvalidOperationException("View is busy")));
        // A restore queued for ever would run before every later request and fail each of them.
        Assert.False(_session.HasPendingRestore(Project));
    }

    [Fact]
    public void RestoreKeepsTheCurrentViewWhenReviewIsInactive()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        Focus(issue, Preview);
        Assert.True(_session.TryResolve(Project, issue, () => true));

        Assert.True(_session.TryRestore(Project, "another view", (view, original) =>
        {
            Assert.Equal(Preview, view);
            Assert.Null(original);
        }));
        Assert.False(_session.HasPendingRestore(Project));
    }

    [Fact]
    public void NumberIsTheLastRunOfDigitsInTheName()
    {
        Assert.Equal(177, CreateIssue("Конфликт177").Number);
        Assert.Equal(1, CreateIssue("Clash 1").Number);
        Assert.Equal(2, CreateIssue("Конфликт12 копия 2").Number);
        Assert.Null(CreateIssue("Конфликт").Number);
    }

    private ClashFocusMode Focus(ClashIssue issue, string activeView, bool zoomed = true, string[]? selection = null)
    {
        ClashFocusMode mode = default;
        _session.Show<string>(Project, activeView, issue, () => selection ?? [],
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
