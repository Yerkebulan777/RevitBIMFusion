using AutoDimensionModule.Planning;


namespace AutoDimensionModule.TextLayout;

internal static class LabelLayoutReuse
{
    internal sealed record Forecast(LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result, ChainFact[] Chains);

    internal sealed record Actual(IReadOnlyList<LayoutLabel> Labels, IReadOnlyList<IReadOnlyList<LabelQuad>> Obstacles, int CreatedChains, Func<(ChainFact[] Chains, int Unread)> ReadMeasurements, Func<IEnumerable<int?>> ReadLabelTraceIds);

    internal static (LabelLayoutResult Layout, bool Reused, bool? InputsMatch) Resolve(Forecast? forecast, Actual actual, Func<bool?, LabelLayoutResult> solve)
    {
        if (forecast is not null)
        {
            (LabelLayoutResult? layout, bool inputsMatch) = TryReuseForecast(forecast, actual);
            return layout is not null ? (layout, true, inputsMatch) : (solve(inputsMatch), false, inputsMatch);
        }

        return (solve(null), false, null);
    }

    internal static (LabelLayoutResult? Layout, bool InputsMatch) TryReuseForecast(Forecast forecast, Actual actual)
    {
        LabelLayoutResult? reused = LabelBatchLayout.TryAdapt(forecast.Result, forecast.Labels, forecast.Obstacles, actual.Labels, actual.Obstacles);
        if (reused is null)
        {
            return (null, false);
        }

        bool matches = MatchesForecastChains(forecast, actual);
        return (matches ? reused : null, true);
    }

    private static bool MatchesForecastChains(Forecast forecast, Actual actual)
    {
        if (forecast.TraceIds.Length != actual.Labels.Count || actual.CreatedChains != forecast.Chains.Length
            || forecast.Chains.Select(static chain => chain.TraceId).Distinct().Count() != forecast.Chains.Length)
        {
            return false;
        }

        (ChainFact[] accepted, int unread) = actual.ReadMeasurements();
        if (unread != 0 || accepted.Length != forecast.Chains.Length)
        {
            return false;
        }

        for (int i = 0; i < accepted.Length; i++)
        {
            ChainFact before = forecast.Chains[i], after = accepted[i];
            if (before.TraceId != after.TraceId || !before.Witnesses.OrderBy(static w => w.AlongMm).SequenceEqual(after.Witnesses.OrderBy(static w => w.AlongMm)))
            {
                return false;
            }
        }

        IEnumerable<int?> traces = actual.ReadLabelTraceIds();
        return traces.SequenceEqual(forecast.TraceIds.Select(static trace => (int?)trace));
    }
}
