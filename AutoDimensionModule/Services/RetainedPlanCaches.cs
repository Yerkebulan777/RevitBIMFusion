using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// One fixed view snapshot: retained reference indices determine all factors except neighbours.
internal sealed class RetainedLineScoreCache
{
    private readonly Dictionary<(int Chain, string References), DimLine> _measurements = [];
    private readonly Dictionary<(int Chain, string References), DimLineCrowding.PreparedLine> _crowding = [];

    internal int Full => _measurements.Count;
    internal int Reused { get; private set; }

    internal DimLine Score(int chain, IReadOnlyList<int> references, Func<DimLine> measure, Func<DimLine, DimLine> completeNeighbours)
    {
        var key = (chain, string.Join(",", references));
        if (!_measurements.TryGetValue(key, out DimLine? completed))
        {
            completed = measure();
            _measurements.Add(key, completed);
        }
        else
        {
            Reused++;
        }

        return completeNeighbours(completed);
    }

    internal DimLine? GetOrMeasure(int chain, IReadOnlyList<int> references, Func<DimLine?> measure)
    {
        var key = (chain, string.Join(",", references));
        if (_measurements.TryGetValue(key, out DimLine? completed))
        {
            Reused++;
            return completed;
        }

        if (measure() is not DimLine created)
        {
            return null;
        }

        _measurements.Add(key, created);
        return created;
    }

    internal DimLine CompleteCrowding(int chain, IReadOnlyList<int> references, DimLine completed, IReadOnlyList<DimLine> neighbours, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        var key = (chain, string.Join(",", references));
        if (!_crowding.TryGetValue(key, out DimLineCrowding.PreparedLine prepared))
        {
            prepared = DimLineCrowding.Prepare(completed, walls);
            _crowding.Add(key, prepared);
        }

        return DimLineCrowding.RecalculateCrowdingAndCrossings(prepared, neighbours);
    }
}

// Piece order is part of the key because it is also the actual label/creation order.
internal sealed class RetainedPlanQualityCache
{
    private readonly Dictionary<string, PlanKey?> _plans = [];

    internal int Full => _plans.Count;
    internal int Reused { get; private set; }

    internal PlanKey? Evaluate(IReadOnlyList<ReferenceLedger.LedgerPiece> pieces, Func<PlanKey?> evaluate)
    {
        string key = string.Join(";", pieces.Select(static piece => piece.Chain + ":" + string.Join(",", piece.References)));
        if (_plans.TryGetValue(key, out PlanKey? known))
        {
            Reused++;
            return known;
        }

        PlanKey? result = evaluate();
        _plans.Add(key, result);
        return result;
    }
}
