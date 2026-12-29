using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashSectionBoxMathTests
{
    [Fact]
    public void PickPointCandidateUsesNearestAnchorAndSharedOnTie()
    {
        var shared = new Box3D(0, 0, 0, 0, 0, 0);
        var raw = new Box3D(10, 0, 0, 10, 0, 0);

        Assert.Equal(shared, ClashSectionBoxMath.PickPointCandidate(shared, raw, [new Box3D(2, 0, 0, 3, 0, 0)]));
        Assert.Equal(raw, ClashSectionBoxMath.PickPointCandidate(shared, raw, [new Box3D(8, 0, 0, 9, 0, 0)]));
        Assert.Equal(shared, ClashSectionBoxMath.PickPointCandidate(shared, raw, [new Box3D(5, 0, 0, 5, 0, 0)]));
    }

    [Fact]
    public void PickPointCandidateChecksAllAnchorsForMultiInstanceLinks()
    {
        // Tower A sits at X=0, Tower B at X=200; raw lands closer to Tower A (50m away)
        // while shared lands directly on Tower B (0m away).
        var shared = new Box3D(200, 10, 5, 200, 10, 5);
        var raw = new Box3D(50, 10, 5, 50, 10, 5);
        Box3D[] anchors =
        [
            new(0, 10, 5, 2, 12, 7),
            new(199, 9, 4, 201, 11, 6),
        ];

        Assert.Equal(shared, ClashSectionBoxMath.PickPointCandidate(shared, raw, anchors));
    }

    [Fact]
    public void PickPointCandidateShortCircuitsWhenCandidatesMatch()
    {
        var point = new Box3D(1, 2, 3, 1, 2, 3);
        int calls = 0;

        Assert.Equal(point, ClashSectionBoxMath.PickPointCandidate(point, point, [], _ => { calls++; return false; }));
        Assert.Equal(0, calls);

        Assert.Equal(point, ClashSectionBoxMath.PickPointCandidate(point, point, [new Box3D(9, 9, 9, 10, 10, 10)], _ => { calls++; return false; }));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void PickPointCandidateWithoutAnchorsUsesNearbyModelAndDefaultsToShared()
    {
        var shared = new Box3D(0, 0, 0, 0, 0, 0);
        var raw = new Box3D(10, 0, 0, 10, 0, 0);

        Assert.Equal(shared, ClashSectionBoxMath.PickPointCandidate(shared, raw, [], point => point == shared));
        Assert.Equal(shared, ClashSectionBoxMath.PickPointCandidate(shared, raw, [], _ => true));
        Assert.Equal(raw, ClashSectionBoxMath.PickPointCandidate(shared, raw, [], point => point == raw));
        Assert.Equal(shared, ClashSectionBoxMath.PickPointCandidate(shared, raw, [], _ => false));
        Assert.Equal(shared, ClashSectionBoxMath.PickPointCandidate(shared, raw, [], hasNearbyModel: null));
    }

    [Fact]
    public void FocusSummaryFormatsNormalAndPointOnlyCases()
    {
        static ClashFocusSummaryInput Base(
            bool hasLocalGeometry,
            int localCount,
            int linkedCount,
            bool hasOverlay = true,
            int missingInLoadedLinkCount = 0,
            bool zoomed = true,
            bool hasOtherSkippedLocal = false) => new(
            ClashName: "К1",
            HasLocalGeometry: hasLocalGeometry,
            LocalCount: localCount,
            LinkedCount: linkedCount,
            HasOverlay: hasOverlay,
            ClosedWorksets: [],
            BlockedByView: false,
            MissingInLoadedLinkCount: missingInLoadedLinkCount,
            Zoomed: zoomed,
            AutoLoadedLinks: 0,
            AddedLinkFileName: null,
            HasOtherSkippedLocal: hasOtherSkippedLocal,
            BlockerNote: null,
            Diagnostic: false,
            ReplacementNote: null);

        Assert.Equal(("К1 · в модели: 1, в связи: 1", ClashMessageSeverity.Info),
            ClashFocusSummary.Format(Base(true, 1, 1)));
        Assert.Equal(("К1 · выбрано: 2", ClashMessageSeverity.Info),
            ClashFocusSummary.Format(Base(true, 2, 0)));

        Assert.Equal(("К1 · по точке конфликта (в модели не найден, в связи: 1)", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(Base(false, 0, 1, missingInLoadedLinkCount: 0, hasOtherSkippedLocal: true)));
        Assert.Equal(("К1 · по точке конфликта (в модели не найден, в связи: 1) · элемент не найден в связи", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(Base(false, 0, 1, missingInLoadedLinkCount: 1)));
        Assert.Equal(("К1 · по точке конфликта (элементы не найдены)", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(Base(false, 0, 0, missingInLoadedLinkCount: 1)));
        Assert.Equal(("К1 · по точке конфликта (нет геометрии в модели, в связи: 1) · элемент не найден в связи", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(Base(false, 1, 1, missingInLoadedLinkCount: 1)));
        Assert.Equal(("К1 · по точке конфликта (нет геометрии в модели)", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(Base(false, 1, 0)));

        var unzoomed = ClashFocusSummary.Format(Base(true, 1, 1, zoomed: false));
        Assert.Equal("К1 · в модели: 1, в связи: 1 · вид не приближен", unzoomed.Text);
        Assert.Equal(ClashMessageSeverity.Error, unzoomed.Severity);
    }
}
