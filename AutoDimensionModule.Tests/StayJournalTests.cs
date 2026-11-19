using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

// Freezes the "stay" rows of the cross-merge journal: reasons are built as data, but the text a reader sees must not drift.
[Collection("DimLineJournal")]
public sealed class StayJournalTests
{
    private static string[] StayRows(IReadOnlyList<DimLine> lines, DimLineContext context, bool exhaustive = false)
    {
        DimLineJournal.Lines.Clear();
        _ = exhaustive ? RoomLineMerger.MergeAcrossRoomsExhaustively(lines, context) : RoomLineMerger.MergeAcrossRooms(lines, context);
        return [.. DimLineJournal.Lines.Where(text => text.Contains("stay") && !text.Contains("Factors"))];
    }

    private static DimLine Across(int id) => Line(id, 0) with { Direction = XYZ.BasisY, ShiftNormal = XYZ.BasisX };

    private static DimLine[] Two() => [Line(1, 160), Line(2, 260) with { AlongMin = Mm(1000), AlongMax = Mm(2000) }];

    private static DimensionReferenceCounter Refs() => new();

    private static PlanWallAxes.Axis Wall(double y, long id) => new(new XYZ(0, Mm(y), 0), XYZ.BasisX, Mm(10000), 0, id);

    private static string[] Run(string name)
    {
        switch (name)
        {
            case "par":
                using (new PairMinScoreScope())
                {
                    return StayRows([Line(1, 0), Across(2)], Context(Refs()));
                }
            case "axis":
                using (new PairMinScoreScope())
                {
                    return StayRows([Line(1, 100), Line(2, 200)], Context(Refs(), own: [Wall(-10000, 1)]));
                }
            case "upperLine":
                using (new PairMinScoreScope(lineMin: 100))
                {
                    return StayRows([Line(1, 160), Line(2, 660)], Context(Refs(), [Wall(0, 100)]));
                }
            case "upperPair":
                using (new PairMinScoreScope(pairMin: 100))
                {
                    return StayRows([Line(1, 0), Line(2, 100)], Context(Refs()));
                }
            case "upperLineSameAxis":
                using (new PairMinScoreScope(lineMin: 100, pairMin: -100))
                {
                    return StayRows([Line(1, 0), Line(2, 100)], Context(Refs()));
                }
            case "perp":
                using (new PairMinScoreScope(maxPerp: 300))
                {
                    return StayRows([Line(1, 0), Line(2, 600) with { Rooms = [new(new ElementId(200), 200)] }], Context(Refs()));
                }
            case "along":
                using (new PairMinScoreScope())
                {
                    return StayRows([Line(1, 0), Line(2, 0) with { AlongMin = Mm(2500), AlongMax = Mm(3400) }], Context(Refs()));
                }
            case "shiftExhaustive":
                using (new PairMinScoreScope(lineMin: 100, pairMin: -100))
                {
                    return StayRows(Two(), Context(Refs(), [Wall(200, 100)]), exhaustive: true);
                }
            case "shiftUpperBound":
                using (new PairMinScoreScope(lineMin: 100, pairMin: -100))
                {
                    return StayRows(Two(), Context(Refs(), [Wall(200, 100)]));
                }
            case "shiftBlocked":
                using (new PairMinScoreScope(lineMin: -100, pairMin: -100))
                {
                    return StayRows(Two(), Context(Refs(), [Wall(200, 100), Wall(500, 101), Wall(-100, 102)]));
                }
            case "exhaustive":
                using (new PairMinScoreScope(lineMin: 100))
                {
                    return StayRows([Line(1, 0), Line(2, 100)], Context(Refs()), exhaustive: true);
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    private static readonly Dictionary<string, string[]> Expected = new()
    {
        ["par"] =
        [
            @"11 DIM CrossMerge #1 stay 0: no pairs H n=+Y 0..900/0",
            @"11 DIM CrossMerge #2 stay 0: no pairs V n=+X 0..900/0",
        ],
        ["perp"] =
        [
            @"11 DIM CrossMerge stay perp>300 x1",
            @"11 DIM CrossMerge #2 stay 1: offset 1 (600>300) H n=+Y 0..900/600",
            @"11 DIM CrossMerge #1 stay 1: offset 1 (600>300) H n=+Y 0..900/0",
        ],
        ["along"] =
        [
            @"11 DIM CrossMerge stay along>1000 x1",
            @"11 DIM CrossMerge #1 stay 1: gap 1 (1600>1000) H n=+Y 0..900/0",
            @"11 DIM CrossMerge #2 stay 1: gap 1 (1600>1000) H n=+Y 2500..3400/0",
        ],
        ["axis"] =
        [
            @"11 DIM CrossMerge #2+1 stay axis 150 [wall-axis #1 1 10150>1500]; axis 200 [wall-axis #1 1 10200>1500]",
            @"11 DIM CrossMerge #2 stay 1: wall 1 H n=+Y 0..900/200",
            @"11 DIM CrossMerge #1 stay 1: wall 1 H n=+Y 0..900/100",
        ],
        ["upperLine"] =
        [
            @"11 DIM CrossMerge #2+1 stay upper-bound line-score 6<100 gap=1 + own=0 + area=1 + stepDens=1 + meanDens=1 + clash=1 + prop=1 + mass=0 + crowd=1; rows=0 (not in total) short 94 (clash not counted) pair Rooms=1 + Overlap=1 + Shift=1 + Collinearity=0.87 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=1 + Duplicates=1 + Center=1 | #2 rooms=100 H n=+Y 0..900/660 ; #1 rooms=100 H n=+Y 0..900/160",
            @"11 DIM CrossMerge #2 stay 1: line-score 1 (6<100) H n=+Y 0..900/660",
            @"11 DIM CrossMerge #1 stay 1: line-score 1 (6<100) H n=+Y 0..900/160",
        ],
        ["upperPair"] =
        [
            @"11 DIM CrossMerge #1+2 stay upper-bound pair-score 9<100 Rooms=1 + Overlap=1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=1 + Duplicates=1 + Center=1 short 91 inputs: Rooms(#1 [100] vs #2 [100], shared=True) Overlap(900/900 mm of the shorter) Shift(opposing=False, weights=Brickwork/Brickwork) Collinearity(perp 100 mm) WallBetween(ids , count 0) Duplicates(reference faces 2/2) Center(distance 100 mm) EndGap(0 mm) | #1 rooms=100 H n=+Y 0..900/0 ; #2 rooms=100 H n=+Y 0..900/100",
            @"11 DIM CrossMerge #1 stay 1: pair-score 1 (9<100) H n=+Y 0..900/0",
            @"11 DIM CrossMerge #2 stay 1: pair-score 1 (9<100) H n=+Y 0..900/100",
        ],
        ["upperLineSameAxis"] =
        [
            @"11 DIM CrossMerge #1+2 stay upper-bound line-score 6<100 gap=1 + own=0 + area=1 + stepDens=1 + meanDens=1 + clash=1 + prop=1 + mass=0 + crowd=1; rows=0 (not in total) short 94 (clash not counted) pair Rooms=1 + Overlap=1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=1 + Duplicates=1 + Center=1 | #1 rooms=100 H n=+Y 0..900/0 ; #2 rooms=100 H n=+Y 0..900/100",
            @"11 DIM CrossMerge #1 stay 1: line-score 1 (6<100) H n=+Y 0..900/0",
            @"11 DIM CrossMerge #2 stay 1: line-score 1 (6<100) H n=+Y 0..900/100",
        ],
        ["exhaustive"] =
        [
            @"11 DIM CrossMerge #1+2 stay line-score 4.03<100 gap=1 + own=0 + area=0.53 + stepDens=1 + meanDens=1 + clash=1 + prop=0 + mass=-0.5 + crowd=1; rows=1 (not in total) short 95.97 (clash not counted) pair Rooms=1 + Overlap=1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=1 + Duplicates=1 + Center=1; line-score 4.03<100 gap=1 + own=0 + area=0.53 + stepDens=1 + meanDens=1 + clash=1 + prop=0 + mass=-0.5 + crowd=1; rows=1 (not in total) short 95.97 (clash not counted) pair Rooms=1 + Overlap=1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=1 + Duplicates=1 + Center=1; line-score 4.03<100 gap=1 + own=0 + area=0.53 + stepDens=1 + meanDens=1 + clash=1 + prop=0 + mass=-0.5 + crowd=1; rows=1 (not in total) short 95.97 (clash not counted) pair Rooms=1 + Overlap=1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=1 + Duplicates=1 + Center=1",
            @"11 DIM CrossMerge #1 stay 1: line-score 1 (4.03<100) H n=+Y 0..900/0",
            @"11 DIM CrossMerge #2 stay 1: line-score 1 (4.03<100) H n=+Y 0..900/100",
        ],
        ["shiftExhaustive"] =
        [
            @"11 DIM CrossMerge #2+1 stay axis 210 [near-wall 100 10<300]; axis 260 [near-wall 100 60<300]; line-score 4.14<100 gap=1 + own=0 + area=0.53 + stepDens=1 + meanDens=1 + clash=1 + prop=0 + mass=-0.39 + crowd=1; rows=1 (not in total) short 95.86 (clash not counted) pair Rooms=1 + Overlap=-1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=0 + Duplicates=-1 + Center=0.99; line-score 0.22<100 gap=-1 + own=0 + area=0.53 + stepDens=1 + meanDens=1 + clash=1 + prop=0 + mass=-0.39 + crowd=-0.92; rows=1 (not in total) short 99.78 (clash not counted) pair Rooms=1 + Overlap=-1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=0 + Duplicates=-1 + Center=0.99",
            @"11 DIM CrossMerge #2 stay 1: wall 1 H n=+Y 1000..2000/260",
            @"11 DIM CrossMerge #1 stay 1: wall 1 H n=+Y 0..900/160",
        ],
        ["shiftUpperBound"] =
        [
            @"11 DIM CrossMerge #2+1 stay upper-bound line-score 6.11<100 gap=1 + own=0 + area=1 + stepDens=1 + meanDens=1 + clash=1 + prop=1 + mass=0.11 + crowd=1; rows=0 (not in total) short 93.89 (clash not counted) pair Rooms=1 + Overlap=-1 + Shift=1 + Collinearity=1 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 + EndGap=1 + WallBetween=0 + Duplicates=-1 + Center=0.99 | #2 rooms=100 H n=+Y 1000..2000/260 ; #1 rooms=100 H n=+Y 0..900/160",
            @"11 DIM CrossMerge #2 stay 1: line-score 1 (6.11<100) H n=+Y 1000..2000/260",
            @"11 DIM CrossMerge #1 stay 1: line-score 1 (6.11<100) H n=+Y 0..900/160",
        ],
        ["shiftBlocked"] =
        [
            @"11 DIM CrossMerge #2+1 stay axis 210 [near-wall 100 10<300]; axis 260 [near-wall 100 60<300]; shift near-wall 101 0<240, shift near-wall 102 0<260",
            @"11 DIM CrossMerge #2 stay 1: wall 1 H n=+Y 1000..2000/260",
            @"11 DIM CrossMerge #1 stay 1: wall 1 H n=+Y 0..900/160",
        ],
    };

    public static TheoryData<string> Scenarios => new() { "par", "perp", "along", "axis", "upperLine", "upperPair", "upperLineSameAxis", "exhaustive", "shiftExhaustive", "shiftUpperBound", "shiftBlocked" };

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void StayRowsKeepTheirText(string name) => Assert.Equal(Expected[name], Run(name));
}
