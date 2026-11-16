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
    public void EquivalentActualAndForecastSegmentsGetSameContext()
    {
        ChainFact fact = new(1, false, 1, 0, 0, [new WitnessFact(0, 0, 0, 1, WitnessHost.Crossing), new WitnessFact(1000, 0, 0, 2, WitnessHost.Crossing)], [], 3000, "", 0, TraceId: 7);
        var rooms = new RoomPointIndex<string>();
        rooms.Add("room", [[new LabelPoint(-10, -10), new LabelPoint(10, -10), new LabelPoint(10, 10), new LabelPoint(-10, 10)]]);
        var preparation = new TextLayoutPreparation<string>(rooms);
        PlanTextForecast.Label predicted = Assert.Single(PlanTextForecast.BuildLabels(fact, Glyph));
        var chain = new TextLayoutPreparation<string>.Chain(0, 0, "actual", Along, Along.Perp);
        var segment = new TextLayoutSegmentData(predicted.Length, predicted.Origin, predicted.DefaultPosition, Glyph.WithVisibleTextWidth(new VisibleText(predicted.CharCount, false)), predicted.CharCount);
        LayoutLabel actual = Assert.Single(TextLayoutPreparation<string>.Prepare(chain, [segment]));
        LayoutLabel forecast = Assert.Single(TextLayoutPreparation<string>.Forecast(fact, Glyph, Along.Perp));
        Assert.Equal(actual with { ChainKey = forecast.ChainKey }, forecast);
        Assert.Equal("room", preparation.FindRoomAt(actual.Origin));
    }
}
