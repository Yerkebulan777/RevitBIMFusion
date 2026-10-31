using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutForecastReuseTests
{
    [Fact]
    public void MatchingForecastReusesPositionsWithActualKeys()
    {
        var (forecast, actual) = CreateFixture();

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.True(attempt.InputsMatch);
        Assert.NotNull(attempt.Layout);
        Assert.Equal(forecast.Result.Placements.Select(p => p?.Position), attempt.Layout.Placements.Select(p => p?.Position));
        Assert.Equal(actual.Labels.Select(LabelCandidates.BuildTextKey), attempt.Layout.Plans.SelectMany(p => p.TextKeys));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedInputsSkipReadingAcceptedMeasurements(bool truncated)
    {
        var (forecast, actual) = CreateFixture();
        LayoutLabel[] changed = [.. actual.Labels];
        if (truncated)
        {
            forecast = forecast with { Result = forecast.Result with { Truncated = true } };
        }
        else
        {
            changed[0] = changed[0] with { Origin = new LabelPoint(10, 10) };
        }
        actual = actual with { Labels = changed, ReadMeasurements = UnexpectedMeasurementRead, ReadLabelTraceIds = UnexpectedTraceRead };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.False(attempt.InputsMatch);
        Assert.Null(attempt.Layout);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InvalidForecastChainCountsSkipReadingAcceptedMeasurements(int change)
    {
        var (forecast, actual) = CreateFixture();
        if (change == 0)
        {
            forecast = forecast with { TraceIds = [10] };
        }
        else if (change == 1)
        {
            actual = actual with { CreatedChains = 1 };
        }
        else
        {
            forecast = forecast with { Chains = [forecast.Chains[0], forecast.Chains[0]] };
        }
        actual = actual with { ReadMeasurements = UnexpectedMeasurementRead, ReadLabelTraceIds = UnexpectedTraceRead };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.True(attempt.InputsMatch);
        Assert.Null(attempt.Layout);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnreadOrMissingAcceptedChainRejectsReuseBeforeReadingLabelTraces(bool unread)
    {
        var (forecast, actual) = CreateFixture();
        ChainFact[] accepted = unread ? forecast.Chains : [forecast.Chains[0]];
        actual = actual with { ReadMeasurements = () => (accepted, unread ? 1 : 0), ReadLabelTraceIds = UnexpectedTraceRead };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.True(attempt.InputsMatch);
        Assert.Null(attempt.Layout);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ChangedAcceptedWitnessOrTraceRejectsReuse(int change)
    {
        var (forecast, actual) = CreateFixture();
        WitnessFact witness = forecast.Chains[0].Witnesses[0];
        WitnessFact changed = change switch
        {
            0 => witness with { HostId = 999 },
            1 => witness with { ReferenceKey = "different reference" },
            2 => witness with { AlongMm = 0.000001 },
            _ => witness,
        };
        ChainFact first = forecast.Chains[0] with { Witnesses = [changed, forecast.Chains[0].Witnesses[1]] };
        if (change == 3)
        {
            first = first with { TraceId = 999 };
        }
        ChainFact[] accepted = [first, forecast.Chains[1]];
        actual = actual with { ReadMeasurements = () => (accepted, 0), ReadLabelTraceIds = UnexpectedTraceRead };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.True(attempt.InputsMatch);
        Assert.Null(attempt.Layout);
    }

    [Fact]
    public void ReorderedWitnessesAndChangedDimensionMetadataStillReuse()
    {
        var (forecast, actual) = CreateFixture();
        ChainFact first = forecast.Chains[0] with { DimensionId = 999, Room = "changed metadata", Witnesses = [.. forecast.Chains[0].Witnesses.Reverse()] };
        ChainFact[] accepted = [first, forecast.Chains[1]];
        actual = actual with { ReadMeasurements = () => (accepted, 0) };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.NotNull(attempt.Layout);
    }

    [Fact]
    public void AcceptedChainsMustKeepForecastOrder()
    {
        var (forecast, actual) = CreateFixture();
        ChainFact[] accepted = [forecast.Chains[1], forecast.Chains[0]];
        actual = actual with { ReadMeasurements = () => (accepted, 0), ReadLabelTraceIds = UnexpectedTraceRead };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.Null(attempt.Layout);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WrongLabelChainMappingRejectsReuse(bool missing)
    {
        var (forecast, actual) = CreateFixture();
        actual = actual with { ReadLabelTraceIds = () => missing ? [10, null] : [20, 10] };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.True(attempt.InputsMatch);
        Assert.Null(attempt.Layout);
    }

    [Fact]
    public void MissingLabelChainCannotMatchTraceZero()
    {
        var (forecast, actual) = CreateFixture();
        ChainFact[] chains = [forecast.Chains[0] with { TraceId = 0 }, forecast.Chains[1]];
        forecast = forecast with { Chains = chains, TraceIds = [0, 20] };
        actual = actual with { ReadMeasurements = () => (chains, 0), ReadLabelTraceIds = () => [null, 20] };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.Null(attempt.Layout);
    }

    [Fact]
    public void MissingLabelTraceEntryRejectsReuse()
    {
        var (forecast, actual) = CreateFixture();
        actual = actual with { ReadLabelTraceIds = () => [10] };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.Null(attempt.Layout);
    }

    [Fact]
    public void MeasurementReaderFailurePropagates()
    {
        var (forecast, actual) = CreateFixture();
        actual = actual with { ReadMeasurements = UnexpectedMeasurementRead };

        Assert.Throws<InvalidOperationException>(() => LabelLayoutReuse.TryReuseForecast(forecast, actual));
    }

    [Fact]
    public void LabelTraceReadStopsAtFirstMismatch()
    {
        var (forecast, actual) = CreateFixture();
        actual = actual with { ReadLabelTraceIds = MismatchedTraceThenFailure };

        var attempt = LabelLayoutReuse.TryReuseForecast(forecast, actual);

        Assert.Null(attempt.Layout);
    }

    private static IEnumerable<int?> MismatchedTraceThenFailure()
    {
        yield return 999;
        throw new InvalidOperationException("Later labels must not be read after a mismatch");
    }

    private static (LabelLayoutReuse.Forecast Forecast, LabelLayoutReuse.Actual Actual) CreateFixture()
    {
        LayoutLabel[] planned = [Label("plan", 0), Label("plan", 1)];
        LayoutLabel[] labels = [Label("actual", 0), Label("actual", 1)];
        IReadOnlyList<LabelQuad>[] obstacles = [[], []];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(planned, obstacles);
        ChainFact[] chains = [Chain(10), Chain(20)];
        var forecast = new LabelLayoutReuse.Forecast(planned, obstacles, [10, 20], solved, chains);
        var actual = new LabelLayoutReuse.Actual(labels, obstacles, chains.Length, () => (chains, 0), () => [10, 20]);
        return (forecast, actual);
    }

    private static ChainFact Chain(int trace) =>
        new(trace, false, 1, 0, 0,
            [new WitnessFact(0, -100, 100, trace, WitnessHost.Grid) { ReferenceKey = "grid" },
             new WitnessFact(1000, -100, 100, trace + 1, WitnessHost.Crossing) { ReferenceKey = "wall" }],
            [], 3000, "", 0, TraceId: trace);

    private static LayoutLabel Label(string key, int chain)
    {
        var point = new LabelPoint(chain * 2, 0);
        return new LayoutLabel(chain, chain, 0, 2, point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.4, 0.15, ChainKey: key + chain, CharCount: 3);
    }

    private static (ChainFact[] Chains, int Unread) UnexpectedMeasurementRead() =>
        throw new InvalidOperationException("Accepted measurements must not be read");

    private static int?[] UnexpectedTraceRead() =>
        throw new InvalidOperationException("Label traces must not be read");
}
