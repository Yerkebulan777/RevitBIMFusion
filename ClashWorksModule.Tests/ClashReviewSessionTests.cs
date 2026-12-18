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
    public void FailedZoomInvalidatesThePreviouslyShownRow()
    {
        ClashIssue first = CreateIssue("Clash 1");
        ClashIssue second = CreateIssue("Clash 2");
        Focus(first, Original);
        Assert.True(_session.CanResolve(Project, Preview, first));

        Focus(second, Preview, zoomed: false);

        Assert.False(_session.CanResolve(Project, Preview, first));
        Assert.False(_session.CanResolve(Project, Preview, second));
        Assert.False(_session.TryResolve(Project, Preview, first, () => throw new InvalidOperationException("Unexpected write")));
    }

    [Fact]
    public void InvalidatingFocusRevokesResolutionAndPreservesTheOriginalView()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original, selection: ["wall"]);
        Focus(issue, Preview);
        Assert.True(_session.CanResolve(Project, Preview, issue));

        _session.InvalidateFocus(Project);

        Assert.False(_session.CanResolve(Project, Preview, issue));
        Assert.Equal(ClashFocusMode.LocalElement, Focus(issue, Preview));
        Assert.True(_session.TryResolve(Project, Preview, issue, () => true));
        Assert.True(_session.TryRestore(Project, Preview, (_, original) =>
        {
            Assert.NotNull(original);
            Assert.Equal(Original, original.Id);
            Assert.Equal(["wall"], original.Selection);
        }));
    }

    [Fact]
    public void ResolutionRequiresTheActiveReviewViewAndAWritableRow()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        Assert.False(_session.TryResolve(Project, Original, issue, () => throw new InvalidOperationException("Unexpected write")));
        Assert.False(_session.CanResolve("other project", Preview, issue));

        ClashIssue readOnly = issue with { RowFingerprint = null };
        Focus(readOnly, Preview);
        Assert.False(_session.TryResolve(Project, Preview, readOnly, () => throw new InvalidOperationException("Unexpected write")));
    }

    [Fact]
    public void WhyNotResolvableNamesTheFirstBlockedCondition()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Assert.Equal("the clash was not zoomed to", _session.WhyNotResolvable(Project, Preview, issue));

        Focus(issue, Original);
        Assert.Equal("the review view is not active", _session.WhyNotResolvable(Project, Original, issue));
        Assert.Null(_session.WhyNotResolvable(Project, Preview, issue));
        Assert.Equal("already resolved", _session.WhyNotResolvable(Project, Preview, issue with { ReportStatus = ClashStatus.Resolved }));
        Assert.Equal("the report row has no status cell of its own", _session.WhyNotResolvable(Project, Preview, issue with { RowFingerprint = null }));

        // The failed zoom leaves no row shown: the earlier one is invalidated with it.
        ClashIssue failed = CreateIssue("Clash 2");
        Focus(failed, Preview, zoomed: false);
        Assert.Equal("the zoom to the clash failed", _session.WhyNotResolvable(Project, Preview, issue));
        Assert.Equal("the clash was not zoomed to", _session.WhyNotResolvable(Project, Preview, failed));
    }

    [Fact]
    public void ResolutionWaitsForTheWriteAndRestoresTheOriginalSelection()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original, selection: ["wall", "duct"]);
        Focus(issue, Preview, selection: ["wall"]);

        Assert.False(_session.TryResolve(Project, Preview, issue, () => false));
        Assert.Equal(ClashStatus.Active, issue.Status);
        Assert.False(_session.HasPendingRestore(Project));
        Assert.True(_session.CanResolve(Project, Preview, issue));

        Assert.True(_session.TryResolve(Project, Preview, issue, () =>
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
    public void RestoreCanBeRetriedAndKeepsTheCurrentViewWhenReviewIsInactive()
    {
        ClashIssue issue = CreateIssue("Clash 1");
        Focus(issue, Original);
        Assert.True(_session.TryResolve(Project, Preview, issue, () => true));

        Assert.Throws<InvalidOperationException>(() =>
            _session.TryRestore(Project, Preview, (_, _) => throw new InvalidOperationException("View is busy")));
        Assert.True(_session.HasPendingRestore(Project));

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
