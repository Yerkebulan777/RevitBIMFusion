using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanTracksTests
{
    [Fact]
    public void IntervalCliqueUsesNearestFreeTracksWithShorterFirstAtSameLeftEdge()
    {
        PlanTrack[] lines = [Line(1, 0, 3000), Line(2, 0, 2000), Line(3, 0, 1000)];
        foreach (PlanTrack[] order in new[] { lines, lines.AsEnumerable().Reverse().ToArray() })
        {
            Dictionary<int, double> tracks = PlanTracks.Propose(order, (_, _) => true);
            Assert.Equal(250, tracks[3]);
            Assert.Equal(350, tracks[2]);
            Assert.Equal(450, tracks[1]);
        }
    }

    [Fact]
    public void TouchingIntervalsReuseTheSameTrack()
    {
        Dictionary<int, double> tracks = PlanTracks.Propose([Line(1, 0, 1000), Line(2, 1000, 2000)], (_, _) => true);
        Assert.Equal(250, tracks[1]);
        Assert.Equal(250, tracks[2]);
    }

    [Fact]
    public void NestedShortIntervalStartingLaterRemainsNearerTheWall()
    {
        PlanTrack shorter = Line(2, 1000, 2000) with { Rows = 2, DesiredMm = 450 };
        Dictionary<int, double> tracks = PlanTracks.Propose([Line(1, 0, 3000), shorter], (_, _) => true);
        Assert.Equal(450, tracks[2]);
        Assert.Equal(650, tracks[1]);
    }

    [Fact]
    public void RequiredRowsReserveTheWholeBand()
    {
        Dictionary<int, double> tracks = PlanTracks.Propose([Line(1, 0, 1000) with { Rows = 2 }, Line(2, 0, 2000)], (_, _) => true);
        Assert.Equal(250, tracks[1]);
        Assert.Equal(450, tracks[2]);
    }

    [Fact]
    public void BlockedTrackTriesTheNextAndNoValidTrackStaysAbsent()
    {
        Assert.Equal(350, PlanTracks.Propose([Line(1, 0, 1000)], (_, offset) => offset > 250)[1]);
        Assert.Empty(PlanTracks.Propose([Line(1, 0, 1000) with { MaxMm = 250 }], (_, _) => false));
    }

    [Fact]
    public void IndistinguishableIntervalsDoNotUseInputIdsToAssignTracks()
        => Assert.Empty(PlanTracks.Propose([Line(2, 0, 1000), Line(1, 0, 1000)], (_, _) => true));

    private static PlanTrack Line(int id, double start, double end) => new(id, start, end, 250, 100, 1, 0, 1000);
}
