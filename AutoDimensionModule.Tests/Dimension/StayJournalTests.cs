using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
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

    [Fact]
    public void DisablingJournalPreservesFinalLines()
    {
        using var minimums = new PairMinScoreScope();
        static (int Id, double Axis, double? Score)[] RunMerge() =>
            [.. RoomLineMerger.MergeAcrossRooms([.. Two(), Across(3)], Context(Refs()))
                .Select(line => (line.TraceId, line.PerpOffset, line.Score?.Total))];

        DimLineJournal.Lines.Clear();
        var expected = RunMerge();
        Assert.NotEmpty(DimLineJournal.Lines);
        DimLineJournal.Lines.Clear();
        try
        {
            DimLineJournal.LogEnabled = false;
            Assert.Equal(expected, RunMerge());
            Assert.Empty(DimLineJournal.Lines);
        }
        finally
        {
            DimLineJournal.LogEnabled = true;
        }
    }

    private static DimLine Across(int id) => Line(id, 0) with { Direction = XYZ.BasisY, ShiftNormal = XYZ.BasisX };

    // Line 2 stands 500 mm from the wall (outside the 300 mm limit): the wall-crossing relaxation for two near parents does not apply.
    private static DimLine[] TwoOneFarFromWall() => [Line(1, 160), Line(2, 700) with { AlongMin = Mm(1000), AlongMax = Mm(2000) }];

    private static DimLine[] Two() => [Line(1, 160), Line(2, 260) with { AlongMin = Mm(1000), AlongMax = Mm(2000) }];

    private static DimensionReferenceCounter Refs() => new();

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
                    return StayRows(TwoOneFarFromWall(), Context(Refs(), [Wall(200, 100)]), exhaustive: true);
                }
            case "shiftUpperBound":
                using (new PairMinScoreScope(lineMin: 100, pairMin: -100))
                {
                    return StayRows(Two(), Context(Refs(), [Wall(200, 100)]));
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
            @"07 DIM CrossMerge #1 stay 0: no pairs H n=+Y 0..900/0",
            @"07 DIM CrossMerge #2 stay 0: no pairs V n=+X 0..900/0",
        ],
        ["perp"] =
        [
            @"07 DIM CrossMerge stay perp>300 x1",
            @"07 DIM CrossMerge #2 stay 1: offset 1 (600>300) H n=+Y 0..900/600",
            @"07 DIM CrossMerge #1 stay 1: offset 1 (600>300) H n=+Y 0..900/0",
        ],
        ["along"] =
        [
            @"07 DIM CrossMerge stay along>1500 x1",
            @"07 DIM CrossMerge #1 stay 1: gap 1 (1600>1500) H n=+Y 0..900/0",
            @"07 DIM CrossMerge #2 stay 1: gap 1 (1600>1500) H n=+Y 2500..3400/0",
        ],
        ["axis"] =
        [
            @"07 DIM CrossMerge #2+#1 stay axis 150 [wall-axis #1 1 10150>1500 @(0,-10000)-(10000,-10000)]; axis 200 [wall-axis #1 1 10200>1500 @(0,-10000)-(10000,-10000)]",
            @"07 DIM CrossMerge #2 stay 1: wall 1 H n=+Y 0..900/200",
            @"07 DIM CrossMerge #1 stay 1: wall 1 H n=+Y 0..900/100",
        ],
        ["upperLine"] =
        [
            @"07 DIM CrossMerge #2+#1 stay upper-bound line-score 0.83<100 line=0.78 (pl=0.67[o=0 cl=1 cr=1] ctx=0.67[a=1 p=1 m=0] dn=1[g=1 md=1 sd=1] walls=5) pair=0.89 | #2 rooms=100 H n=+Y 0..900/660 ; #1 rooms=100 H n=+Y 0..900/160",
            @"07 DIM CrossMerge #2 stay 1: line-score 1 (0.83<100) H n=+Y 0..900/660",
            @"07 DIM CrossMerge #1 stay 1: line-score 1 (0.83<100) H n=+Y 0..900/160",
        ],
        ["upperPair"] =
        [
            @"07 DIM CrossMerge #1+#2 stay upper-bound pair-score 0.98<100 Rooms=1 + Overlap=1 + Shift=1 + Collinearity=0.82 + Common=1 faces=1 bonus=0 supports=[900:2] evidence=1 geo=900mm + EndGap=1 + WallBetween=1 + Duplicates=1 + Center=1 short 99.02 inputs: rooms=[100]/[100] shared overlap=900/900 shift=same weights=Brickwork/Brickwork perp=100 WallBetween(ids , count 0) refs=2/2 center=100 gap=0 mm | #1 rooms=100 H n=+Y 0..900/0 ; #2 rooms=100 H n=+Y 0..900/100",
            @"07 DIM CrossMerge #1 stay 1: pair-score 1 (0.98<100) H n=+Y 0..900/0",
            @"07 DIM CrossMerge #2 stay 1: pair-score 1 (0.98<100) H n=+Y 0..900/100",
        ],
        ["upperLineSameAxis"] =
        [
            @"07 DIM CrossMerge #1+#2 stay upper-bound line-score 0.88<100 line=0.78 (pl=0.67[o=0 cl=1 cr=1] ctx=0.67[a=1 p=1 m=0] dn=1[g=1 md=1 sd=1] walls=5) pair=0.98 | #1 rooms=100 H n=+Y 0..900/0 ; #2 rooms=100 H n=+Y 0..900/100",
            @"07 DIM CrossMerge #1 stay 1: line-score 1 (0.88<100) H n=+Y 0..900/0",
            @"07 DIM CrossMerge #2 stay 1: line-score 1 (0.88<100) H n=+Y 0..900/100",
        ],
        ["exhaustive"] =
        [
            @"07 DIM CrossMerge #1+#2 stay line-score 0.7<100 line=0.42 (pl=0.33[o=0 cl=0 cr=1] ctx=0.01[a=0.53 p=0 m=-0.5] dn=0.93[g=1 md=0.78 sd=1]) pair=0.98 x2",
            @"07 DIM CrossMerge #1 stay 1: line-score 1 (0.7<100) H n=+Y 0..900/0",
            @"07 DIM CrossMerge #2 stay 1: line-score 1 (0.7<100) H n=+Y 0..900/100",
        ],
        ["shiftExhaustive"] =
        [
            @"07 DIM CrossMerge #2+#1 stay axis 430 [near-wall 100 230<300]; line-score 0.38<100 line=0.46 (pl=0.33[o=0 cl=0 cr=1] ctx=0.05[a=0.53 p=0 m=-0.39] dn=1[g=1 md=1 sd=1]) pair=0.29",
            @"07 DIM CrossMerge #2 stay 1: wall 1 H n=+Y 1000..2000/700",
            @"07 DIM CrossMerge #1 stay 1: wall 1 H n=+Y 0..900/160",
        ],
        ["shiftUpperBound"] =
        [
            @"07 DIM CrossMerge #2+#1 stay upper-bound line-score 0.59<100 line=0.79 (pl=0.67[o=0 cl=1 cr=1] ctx=0.7[a=1 p=1 m=0.11] dn=1[g=1 md=1 sd=1] walls=5) pair=0.4 | #2 rooms=100 H n=+Y 1000..2000/260 ; #1 rooms=100 H n=+Y 0..900/160",
            @"07 DIM CrossMerge #2 stay 1: line-score 1 (0.59<100) H n=+Y 1000..2000/260",
            @"07 DIM CrossMerge #1 stay 1: line-score 1 (0.59<100) H n=+Y 0..900/160",
        ],
    };

    public static TheoryData<string> Scenarios => new() { "par", "perp", "along", "axis", "upperLine", "upperPair", "upperLineSameAxis", "exhaustive", "shiftExhaustive", "shiftUpperBound" };

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void StayRowsKeepTheirText(string name) => Assert.Equal(Expected[name], Run(name));

    [Fact]
    public void OffsetTallyCountsAllMissesWhenCloserMissArrivesSecond()
    {
        using var scope = new PairMinScoreScope(maxPerp: 300);
        DimLine[] lines =
        [
            Line(2, 1000) with { Weight = BoundaryWeight.Insulation, Rooms = [new(new ElementId(200), 200)] },
            Line(3, 600) with { Weight = BoundaryWeight.Brickwork, Rooms = [new(new ElementId(300), 300)] },
            Line(1, 0) with { Weight = BoundaryWeight.Auxiliary, Rooms = [new(new ElementId(100), 100)] },
        ];

        string[] stays = StayRows(lines, Context(Refs()));

        Assert.Contains(@"07 DIM CrossMerge #1 stay 2: offset 2 (600>300) H n=+Y 0..900/0", stays);
    }
}
