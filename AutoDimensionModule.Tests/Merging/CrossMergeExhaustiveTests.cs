using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CrossMergeExhaustiveTests
{
    [Theory]
    [InlineData(0, 0, 1, 1, 1, false)]
    [InlineData(400, -400, 1, -1, 1, true)]
    [InlineData(800, -200, -1, 1, -1, false)]
    [InlineData(1500, -1000, 1, -1, -1, true)]
    public void OptimizedSearchMatchesExhaustiveForEveryInputOrder(double secondOffset, double thirdOffset, int firstNormal, int secondNormal, int thirdNormal, bool strict)
    {
        using var pairMin = new PairMinScoreScope(lineMin: strict ? 1 : -100, pairMin: strict ? 1 : -100);
        DimLine[] source =
        [
            Line(1, 0, sign: firstNormal, length: 900),
            Line(2, secondOffset, sign: secondNormal, length: 900) with { AlongMin = Mm(1000), AlongMax = Mm(1900), Weight = BoundaryWeight.Insulation },
            Line(3, thirdOffset, sign: thirdNormal, length: 900) with { AlongMin = Mm(2000), AlongMax = Mm(2900), Weight = BoundaryWeight.RoomHole },
        ];
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] order in orders)
        {
            DimLine[] input = [.. order.Select(index => source[index])];
            var optimized = RoomLineMerger.MergeAcrossRooms(input, Context(new DimensionReferenceCounter()));
            var exhaustive = RoomLineMerger.MergeAcrossRoomsExhaustively(input, Context(new DimensionReferenceCounter()));

            Assert.Equal(exhaustive.Select(Describe).OrderBy(x => x), optimized.Select(Describe).OrderBy(x => x));
        }
    }

    private static string Describe(DimLine line) =>
        $"{Math.Round(line.AlongMin, 8)}:{Math.Round(line.AlongMax, 8)}:{Math.Round(line.PerpOffset, 8)}:"
        + $"{Math.Round(line.ShiftNormal.X, 8)}:{Math.Round(line.ShiftNormal.Y, 8)}:"
        + string.Join(",", line.OwnBoundaryElementIds.Select(id => id.Value).OrderBy(id => id));
}
