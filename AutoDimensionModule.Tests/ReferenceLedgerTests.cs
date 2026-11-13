using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ReferenceLedgerTests
{
    private const long CommonWall = 10;

    [Fact]
    public void LabelsTakeWidthFromDigitsOfSegmentValue()
    {
        List<LabelFact> labels = ReferenceLedger.BuildSegmentLabels([Jamb(12400), Jamb(0), Jamb(625), Jamb(625)], Width, 250);

        Assert.Equal([300.0, 500.0], labels.Select(static label => label.WidthMm));
    }

    private static double Width(int chars) => chars * 100;

    private static WitnessFact Jamb(double alongMm) => new(alongMm, -100, 100, CommonWall, WitnessHost.Along);

}
