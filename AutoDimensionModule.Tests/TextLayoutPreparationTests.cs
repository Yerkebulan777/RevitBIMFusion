using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class TextLayoutPreparationTests
{
    private static readonly LabelMetrics Glyph = LabelLayoutConfig.CreateMetrics(0.01, 1);
    private static readonly LabelPoint Along = new(1, 0);

    [Fact]
    public void OwnRoomUsesNearbyProbesAndCachesThem()
    {
        var rooms = new RoomPointIndex<string>();
        rooms.Add("room", [[new LabelPoint(-1, -1), new LabelPoint(1, -1), new LabelPoint(1, 1), new LabelPoint(-1, 1)]]);
        var preparation = new TextLayoutPreparation<string>(rooms, true);
        var chain = new TextLayoutPreparation<string>.Chain(0, 0, "chain", Along, Along.Perp);
        var segment = new TextLayoutSegmentData(2, new LabelPoint(0, 0), new LabelPoint(0, 0), Glyph, 4);
        var result = preparation.Prepare(chain, [segment], sampleSegments: true);
        Assert.Equal("room", Assert.Single(result.Homes));
        LayoutLabel label = Assert.Single(result.Labels);
        Assert.True(label.StaysInRoom!(new LabelPoint(1.01, 0)));
        int before = preparation.RoomQueries;
        Assert.True(label.StaysInRoom(new LabelPoint(1.01, 0)));
        Assert.Equal(before, preparation.RoomQueries);
    }

    [Fact]
    public void NearestRoomAlongUsesOriginalNeighborMembershipWithoutCascade()
    {
        var rooms = new RoomPointIndex<string>();
        rooms.Add("room", [[new LabelPoint(-1, -1), new LabelPoint(1, -1), new LabelPoint(1, 1), new LabelPoint(-1, 1)]]);
        var preparation = new TextLayoutPreparation<string>(rooms, true);
        var chain = new TextLayoutPreparation<string>.Chain(0, 0, "chain", Along, Along.Perp);
        TextLayoutSegmentData Segment(double x) => new(1, new LabelPoint(x, 0), new LabelPoint(x, 0), Glyph, 3);
        var result = preparation.Prepare(chain, [Segment(0), Segment(1.1), Segment(1.2)], sampleSegments: false);
        Assert.Equal("room", result.Homes[1]);
        Assert.Equal(AlongDirection.Negative, result.Labels[1].RoomAlong);
        Assert.Null(result.Homes[2]);
        Assert.True(result.Labels[2].Roomless);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void NoPlacedRoomsDiffersFromOutsideExistingRooms(bool hasRooms, bool roomless)
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), hasRooms);
        var chain = new TextLayoutPreparation<string>.Chain(5, 2, "chain", Along, Along.Perp);
        LayoutLabel label = Assert.Single(preparation.Prepare(chain, [new TextLayoutSegmentData(1, default, default, Glyph, 3)], false).Labels);
        Assert.Equal(roomless, label.Roomless);
        Assert.Equal(5, label.Id);
        Assert.Equal(2, label.ChainId);
    }

    [Fact]
    public void EquivalentActualAndForecastSegmentsGetSameContext()
    {
        ChainFact fact = new(1, false, 1, 0, 0, [new WitnessFact(0, 0, 0, 1, WitnessHost.Crossing), new WitnessFact(1000, 0, 0, 2, WitnessHost.Crossing)], [], 3000, "", 0, TraceId: 7);
        var rooms = new RoomPointIndex<string>();
        rooms.Add("room", [[new LabelPoint(-10, -10), new LabelPoint(10, -10), new LabelPoint(10, 10), new LabelPoint(-10, 10)]]);
        var preparation = new TextLayoutPreparation<string>(rooms, true, verifyRooms: true);
        PlanTextForecast.Label predicted = Assert.Single(PlanTextForecast.BuildLabels(fact, Glyph));
        var chain = new TextLayoutPreparation<string>.Chain(0, 0, "actual", Along, Along.Perp);
        var segment = new TextLayoutSegmentData(predicted.Length, predicted.Origin, predicted.DefaultPosition, Glyph.WithVisibleTextWidth(new VisibleText(predicted.CharCount, false)), predicted.CharCount);
        LayoutLabel actual = Assert.Single(preparation.Prepare(chain, [segment], true).Labels);
        LayoutLabel forecast = Assert.Single(preparation.Forecast(fact, Glyph, Along.Perp));
        Assert.Equal(actual with { ChainKey = forecast.ChainKey, StaysInRoom = forecast.StaysInRoom }, forecast);
        Assert.True(Assert.Single(preparation.Samples).Segment);
        Assert.Equal(2, preparation.RoomQueries);
        Assert.True(actual.StaysInRoom!(actual.Origin));
        Assert.True(forecast.StaysInRoom!(forecast.Origin));
    }
    [Fact]
    public void RoomCostAndVerificationSamplesStayRunLocal()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false, verifyRooms: true);
        for (int i = 0; i < TextLayoutPreparation<string>.ProbeSampleStep - 1; i++)
        {
            preparation.FindRoomAt(default);
        }
        Assert.Empty(preparation.Samples);
        preparation.FindRoomAt(default);
        Assert.False(Assert.Single(preparation.Samples).Segment);
        preparation.FindRoomAt(default, segment: true);
        Assert.Equal([false, true], preparation.Samples.Select(sample => sample.Segment));
        Assert.Equal(51, preparation.RoomQueries);
        Assert.True(preparation.RoomMs >= 0);
        var nextRun = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        nextRun.FindRoomAt(default, segment: true);
        Assert.Empty(nextRun.Samples);
        Assert.Equal(1, nextRun.RoomQueries);
        Assert.Equal(51, preparation.RoomQueries);
    }

}
