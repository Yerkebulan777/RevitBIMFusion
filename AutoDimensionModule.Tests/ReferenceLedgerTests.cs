using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ReferenceLedgerTests
{
    // Общая стена вдоль X на Y = 0, толщина 200: грани проёма — perp −100…100.
    private const long CommonWall = 10;

    [Fact]
    public void CrowdedCorridorGivesOpeningToRoomWithFreeText()
    {
        // Коридор 625 мм (ρ > 1) и комната 4000 мм (ρ < 1) через общую стену с проёмом 200…400.
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.Assign([corridor, room]);

        Assert.Equal([null, new LedgerOwner(1, 1), new LedgerOwner(1, 2), null], owners[0]);
        Assert.All(owners[1], static owner => Assert.Null(owner));
    }

    [Fact]
    public void EndFaceOfOtherChainGoesToItEvenIfItIsDenser()
    {
        // sparse: торцы 0 и 4000, проём 1000…2000 внутри. dense: торец 1000, внутри 2000.
        ChainFact sparse = Horizontal(0, -500, Cross(0, -3000, -100, 1), Jamb(1000), Jamb(2000), Cross(4000, -3000, -100, 2));
        ChainFact dense = Horizontal(1, 500, Jamb(1000), Jamb(2000), Cross(2300, 100, 3000, 3));

        LedgerOwner?[][] owners = ReferenceLedger.Assign([sparse, dense]);

        Assert.Equal([null, new LedgerOwner(1, 0), null, null], owners[0]);
        Assert.Equal([null, new LedgerOwner(0, 2), null], owners[1]);
    }

    [Fact]
    public void FaceThroughBothLinesStaysWithBoth()
    {
        ChainFact first = Horizontal(0, -500, Cross(-500, -3000, -100, 5), Cross(1000, -3000, 3000, 1), Cross(2000, -3000, -100, 6));
        ChainFact second = Horizontal(1, 500, Cross(-800, 100, 3000, 7), Cross(1000, -3000, 3000, 1), Cross(2500, 100, 3000, 8));

        LedgerOwner?[][] owners = ReferenceLedger.Assign([first, second]);

        Assert.All(owners.SelectMany(static chain => chain), static owner => Assert.Null(owner));
    }

    [Fact]
    public void PerimeterKeepsFacadeOpeningEvenWhenDenser()
    {
        ChainFact perimeter = Horizontal(0, -1500, Cross(0, -3000, -100, 1), Jamb(200), Jamb(400), Cross(625, -3000, -100, 2)) with { IsPerimeter = true };
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), Jamb(200), Jamb(400), Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.Assign([perimeter, room]);

        Assert.All(owners[0], static owner => Assert.Null(owner));
        Assert.Equal([null, new LedgerOwner(0, 1), new LedgerOwner(0, 2), null], owners[1]);
    }

    [Fact]
    public void CrossingElementFacesAreNotGivenAwayByTextDensity()
    {
        WitnessFact first = Jamb(200) with { CrossesLine = true };
        WitnessFact second = Jamb(400) with { CrossesLine = true };
        ChainFact corridor = Horizontal(0, -500, Cross(0, -3000, -100, 1), first, second, Cross(625, -3000, -100, 2));
        ChainFact room = Horizontal(1, 500, Cross(-1000, 100, 3000, 3), first, second, Cross(3000, 100, 3000, 4));

        LedgerOwner?[][] owners = ReferenceLedger.Assign([corridor, room]);

        Assert.All(owners.SelectMany(static chain => chain), static owner => Assert.Null(owner));
    }

    [Fact]
    public void LabelsTakeWidthFromDigitsOfSegmentValue()
    {
        List<LabelFact> labels = ReferenceLedger.Labels([Jamb(12400), Jamb(0), Jamb(625), Jamb(625)], Width, 250);

        Assert.Equal([300.0, 500.0], labels.Select(static label => label.WidthMm));
    }

    // Подписи по числу цифр: 100 мм на символ.
    private static double Width(int chars) => chars * 100;

    private static ChainFact Horizontal(long id, double perpMm, params WitnessFact[] witnesses)
        => new(id, false, 1, 0, perpMm, witnesses, ReferenceLedger.Labels(witnesses, Width, 250), 3000, 0, 0, string.Empty, 0);

    private static WitnessFact Jamb(double alongMm) => new(alongMm, -100, 100, CommonWall, WitnessHost.Along);

    private static WitnessFact Cross(double alongMm, double perpMin, double perpMax, long host)
        => new(alongMm, perpMin, perpMax, host, WitnessHost.Crossing);
}
