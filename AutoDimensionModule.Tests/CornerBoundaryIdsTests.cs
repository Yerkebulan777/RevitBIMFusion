using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CornerBoundaryIdsTests
{
    [Theory]
    [InlineData(15)]
    [InlineData(45)]
    [InlineData(90)]
    public void AlreadyConnectedCornersProbeBothDirectionsAndAdoptOnlyTheirHosts(double angle)
    {
        DimLine first = Line(1, XYZ.Zero, Corner);
        DimLine second = Angled(2, angle, Corner);
        List<DimLine> stitched = RoomLineCornerJoin.StitchCorners([first, second]);
        int calls = 0;

        List<DimLine> result = RoomLineCornerJoin.AttachIds(stitched, cutZ: 17, (point, points) =>
        {
            calls++;
            Assert.Equal(Corner.X, point.X, 9);
            Assert.Equal(Corner.Y, point.Y, 9);
            Assert.Equal(17, point.Z);
            XYZ direction = (points[1] - points[0]).Normalize();
            return [new ElementId(direction.Y == 0 ? 1 : 2)];
        });

        Assert.Equal(2, calls);
        Assert.Equal(new long[] { 1, 2 }, Ids(result[0]));
        Assert.Equal(new long[] { 1, 2 }, Ids(result[1]));
        Assert.Equal("corner", result[0].Adopted[2]);
        Assert.Equal("corner", result[1].Adopted[1]);
    }

    [Fact]
    public void BothCornerLinesReceiveEveryProbedIdWithoutDuplicates()
    {
        DimLine first = Line(1, XYZ.Zero, Corner).WithAdopted([new ElementId(3)], "reach");
        DimLine second = Angled(2, 45, Corner);

        List<DimLine> result = RoomLineCornerJoin.AttachIds([first, second], 0, (_, points) =>
            (points[1] - points[0]).Y == 0
                ? [new ElementId(3), new ElementId(3), ElementId.InvalidElementId]
                : [new ElementId(4), new ElementId(3), new ElementId(0)]);

        Assert.Equal(new long[] { 1, 3, 4 }, Ids(result[0]));
        Assert.Equal(new long[] { 2, 3, 4 }, Ids(result[1]));
        Assert.Equal("reach", result[0].Adopted[3]);
        Assert.Equal("corner", result[0].Adopted[4]);
        Assert.Equal("corner", result[1].Adopted[3]);
        Assert.Equal("corner", result[1].Adopted[4]);
        Assert.DoesNotContain(1L, result[0].Adopted.Keys);
        Assert.DoesNotContain(2L, result[1].Adopted.Keys);
    }

    [Fact]
    public void StitchedCornersProbeTheNewIntersectionInsteadOfOriginalEnds()
    {
        DimLine first = Line(1, XYZ.Zero, new XYZ(Mm(900), 0, 0));
        DimLine second = Angled(2, 90, Corner + new XYZ(0, Mm(100), 0));
        List<DimLine> stitched = RoomLineCornerJoin.StitchCorners([first, second]);
        int calls = 0;

        List<DimLine> result = RoomLineCornerJoin.AttachIds(stitched, 0, (point, _) =>
        {
            calls++;
            Assert.Equal(Corner.X, point.X, 9);
            Assert.Equal(0, point.Y, 9);
            return [new ElementId(1), new ElementId(2), new ElementId(99), ElementId.InvalidElementId];
        });

        Assert.Equal(2, calls);
        Assert.Equal(new long[] { 1, 2, 99 }, Ids(result[0]));
        Assert.Equal(new long[] { 1, 2, 99 }, Ids(result[1]));
        Assert.Equal(Mm(1000), result[0].AlongMax, 9);
    }

    [Fact]
    public void AngledTeeCornerProbesThePassingLinesDirectionToo()
    {
        DimLine passing = Line(1, XYZ.Zero, Corner * 2);
        DimLine branch = Angled(2, 45, Corner);
        int calls = 0;

        List<DimLine> result = RoomLineCornerJoin.AttachIds([passing, branch], 0, (_, points) =>
        {
            calls++;
            return [new ElementId((points[1] - points[0]).Y == 0 ? 1 : 2)];
        });

        Assert.Equal(2, calls);
        Assert.Equal(new long[] { 1, 2 }, Ids(result[0]));
        Assert.Equal(new long[] { 1, 2 }, Ids(result[1]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvisibleLineNeverTriggersCornerProbe(bool invisibleFirst)
    {
        DimLine first = Line(1, XYZ.Zero, Corner);
        DimLine second = Angled(2, 90, Corner);
        if (invisibleFirst)
        {
            first = first with { Weight = BoundaryWeight.Invisible };
        }
        else
        {
            second = second with { Weight = BoundaryWeight.Invisible };
        }

        List<DimLine> result = RoomLineCornerJoin.AttachIds([first, second], 0, (_, _) => throw new InvalidOperationException("Invisible was probed"));

        Assert.Same(first, result[0]);
        Assert.Same(second, result[1]);
    }

    [Fact]
    public void ParallelAndUnconnectedEndsAreNotCorners()
    {
        DimLine first = Line(1, XYZ.Zero, Corner);
        DimLine parallel = Line(2, Corner, Corner * 2);
        DimLine distant = Angled(3, 90, Corner + new XYZ(0, Mm(40), 0));

        List<DimLine> result = RoomLineCornerJoin.AttachIds([first, parallel, distant], 0, (_, _) => throw new InvalidOperationException("Not a corner"));

        Assert.All(result, static line => Assert.Empty(line.Adopted));
    }

    [Fact]
    public void CornerProbeJournalLogsOnlyEmptyProbesOnItsOwnStage()
    {
        DimLineJournal.Lines.Clear();
        DimLineJournal.CornerJoinDebugEnabled = true;
        try
        {
            _ = RoomLineCornerJoin.AttachIds([Line(1, XYZ.Zero, Corner), Angled(2, 90, Corner)], 0,
                (_, _) => [new ElementId(99), new ElementId(2), new ElementId(1)]);
            Assert.Empty(DimLineJournal.Lines);

            _ = RoomLineCornerJoin.AttachIds([Line(1, XYZ.Zero, Corner), Angled(2, 90, Corner)], 0, (_, _) => []);

            Assert.Equal(2, DimLineJournal.Lines.Count);
            Assert.All(DimLineJournal.Lines, static row =>
            {
                Assert.StartsWith("05 DIM CornerJoin ", row);
                Assert.Contains("corner-probe point=", row);
                Assert.Contains("no hits", row);
            });
        }
        finally
        {
            DimLineJournal.CornerJoinDebugEnabled = false;
            DimLineJournal.Lines.Clear();
        }
    }

    private static readonly XYZ Corner = new(Mm(1000), 0, 0);

    private static DimLine Angled(int id, double degrees, XYZ start)
    {
        double radians = degrees * Math.PI / 180;
        var direction = new XYZ(Math.Cos(radians), Math.Sin(radians), 0);
        return Line(id, start, start + direction * Mm(1000));
    }

    private static DimLine Line(int id, XYZ start, XYZ end)
    {
        XYZ direction = (end - start).Normalize();
        var normal = new XYZ(-direction.Y, direction.X, 0);
        RoomLineCornerJoin.AxisSpan span = RoomLineCornerJoin.CreateAxisSpan(start, end, direction, normal);
        return new DimLine(direction, normal, span.AlongMin, span.AlongMax, span.PerpOffset, [])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
        };
    }

    private static long[] Ids(DimLine line) => [.. line.BoundaryRawIds.OrderBy(static id => id)];

    private static double Mm(double value) => UnitManager.MmToFoot(value);
}
