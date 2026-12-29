using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashFocusSummaryTests
{
    private static readonly ClashFocusSummaryInput DefaultInput = new(
        ClashName: "К1",
        HasLocalGeometry: true,
        LocalCount: 1,
        LinkedCount: 1,
        HasOverlay: true,
        ClosedWorksets: [],
        BlockedByView: false,
        MissingInLoadedLinkCount: 0,
        Zoomed: true,
        AutoLoadedLinks: 0,
        AddedLinkFileName: null,
        HasOtherSkippedLocal: false,
        BlockerNote: null,
        Diagnostic: false,
        ReplacementNote: null);

    [Fact]
    public void FocusSummaryFormatsNormalAndPointOnlyCases()
    {
        Assert.Equal(("К1 · в модели: 1, в связи: 1", ClashMessageSeverity.Info),
            ClashFocusSummary.Format(DefaultInput));
        Assert.Equal(("К1 · выбрано: 2", ClashMessageSeverity.Info),
            ClashFocusSummary.Format(DefaultInput with { LocalCount = 2, LinkedCount = 0 }));

        Assert.Equal(("К1 · по точке конфликта (в модели не найден, в связи: 1)", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(DefaultInput with { HasLocalGeometry = false, LocalCount = 0, HasOtherSkippedLocal = true }));
        Assert.Equal(("К1 · по точке конфликта (в модели не найден, в связи: 1) · элемент не найден в связи", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(DefaultInput with { HasLocalGeometry = false, LocalCount = 0, MissingInLoadedLinkCount = 1 }));
        Assert.Equal(("К1 · по точке конфликта (элементы не найдены)", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(DefaultInput with { HasLocalGeometry = false, LocalCount = 0, LinkedCount = 0, MissingInLoadedLinkCount = 1 }));
        Assert.Equal(("К1 · по точке конфликта (нет геометрии в модели, в связи: 1) · элемент не найден в связи", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(DefaultInput with { HasLocalGeometry = false, MissingInLoadedLinkCount = 1 }));
        Assert.Equal(("К1 · по точке конфликта (нет геометрии в модели)", ClashMessageSeverity.Warning),
            ClashFocusSummary.Format(DefaultInput with { HasLocalGeometry = false, LinkedCount = 0 }));

        var unzoomed = ClashFocusSummary.Format(DefaultInput with { Zoomed = false });
        Assert.Equal("К1 · в модели: 1, в связи: 1 · вид не приближен", unzoomed.Text);
        Assert.Equal(ClashMessageSeverity.Error, unzoomed.Severity);
    }
}
