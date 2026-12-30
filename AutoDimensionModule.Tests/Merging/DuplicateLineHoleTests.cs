using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Selection;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DuplicateLineHoleTests
{
    [Fact]
    public void OppositeHoleSidesWithOneSharedWallAreDuplicates()
    {
        // TEST_AR1_M3, DimStep.SmallRoom: two horizontal 500 mm RoomHole lines 1300 mm apart (t324 above, t328 below), both along 3625..4125.
        // Face positions are assumed: the shared wall 5198563 at the start, the other hosts at the end (the log does not record them).
        var upper = Hole(324, 1.87, XYZ.BasisY, 22725, [5198455, 5198563], [500, 0]);
        var lower = Hole(328, 2.54, XYZ.BasisY.Negate(), -21425, [5198512, 5198563], [500, 0]);

        var decisions = DuplicateLineFilter.SelectSurvivingLines([upper, lower]);

        Assert.Contains(1, decisions[0].Partners);
        Assert.Contains(0, decisions[1].Partners);
        DuplicateLineFilter.Removal removal = Assert.IsType<DuplicateLineFilter.Removal>(decisions[0].Removal);
        Assert.True(removal.SameFaces);
        Assert.False(removal.Similar);
        Assert.Equal([1], removal.CoveringLines);
        Assert.Null(decisions[1].Removal);
    }

    private static DuplicateLineFilter.Candidate Hole(int trace, double score, XYZ normal, double perpMm, long[] hosts, double[] alongMm)
    {
        var line = new DimLine(XYZ.BasisX, normal, UnitManager.MmToFoot(3625), UnitManager.MmToFoot(4125), UnitManager.MmToFoot(perpMm), [])
        {
            Weight = BoundaryWeight.RoomHole,
        };
        return new([.. hosts], [.. hosts.Select(host => host + ":segment")], score, trace, line)
        {
            FaceAlongMm = alongMm,
            FaceHostIds = hosts,
        };
    }
}
