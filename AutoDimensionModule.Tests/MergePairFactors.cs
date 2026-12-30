using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;


namespace AutoDimensionModule.Tests;

// Pair factors of a merge, computed directly: the journal row of an accepted merge only carries "(line + pair)" totals.
internal static class MergePairFactors
{
    internal static DimPairScore Of(DimLine first, DimLine second, IReadOnlyList<PlanWallAxes.Axis>? walls = null, IEnumerable<DimLine>? pass = null)
    {
        MergeFrame frame = MergeFrame.Create(first, second);
        (DimPairScore basePair, double facesShare) = RoomMergePair.CalculateBasePairScore(first, second, frame, walls ?? []);
        var supports = new SupportUsage();
        foreach (DimLine line in pass ?? [first, second])
        {
            supports.Add(line);
        }

        return RoomMergePair.CompletePairScore(basePair, facesShare, frame, first, second, supports);
    }
}
