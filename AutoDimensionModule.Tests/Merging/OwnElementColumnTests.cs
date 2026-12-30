using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;
using static AutoDimensionModule.Tests.TestUnits;

namespace AutoDimensionModule.Tests;

// «Свои элементы»: a column counts like an own wall, measured from its location point (centre), not from a face.
[Collection("DimLineJournal")]
public sealed class OwnElementColumnTests
{
    private const long ColumnId = 7;

    private static DimLineContext ContextWithColumn(double xMm, double yMm, double halfMm = 375)
        => new(new View(), new DimensionReferenceCounter(), [], [], new TraceIds())
        {
            ColumnCenters = [new ColumnCenter(ColumnId, new XYZ(Mm(xMm), Mm(yMm), 0), Mm(halfMm), Mm(halfMm))],
        };

    [Theory]
    [InlineData(2500, false)] // 1500 mm from the centre is still within OwnWallMaxMm
    [InlineData(2600, true)] // 1600 mm from the centre; the face is only 1225 mm away, so the face is not what is measured
    [InlineData(-600, true)] // 1600 mm behind the column
    public void AxisBeyondLimitFromColumnCentreIsRejectedInTheShiftDirection(int newPerpMm, bool rejected)
    {
        DimLineContext context = ContextWithColumn(0, 1000);
        DimLine withColumn = Line((int)ColumnId, 1000);
        DimLine other = Line(8, 1000);

        string? reason = RoomMergePair.GetOwnWallRejectionReason(withColumn, other, Mm(newPerpMm), context.Own, DimLineStyles.CrossMerge);

        Assert.Equal(rejected, reason is not null);
        if (rejected)
        {
            Assert.Contains("wall-axis", reason);
            Assert.Contains(ColumnId.ToString(), reason);
        }
    }

    [Theory]
    [InlineData(2500, false)]
    [InlineData(2600, true)]
    public void ColumnDistanceDoesNotDependOnTheShiftNormalDirection(int newPerpMm, bool rejected)
    {
        // A vertical line (shift along X) sees the same column centre at x = 1000.
        DimLineContext context = ContextWithColumn(1000, 0);
        DimLine vertical = new(XYZ.BasisY, XYZ.BasisX, 0, Mm(900), Mm(1000), [new(new ElementId(100), 100)])
        {
            TraceId = 1,
            OwnBoundaryElementIds = [new ElementId(ColumnId)],
        };

        string? reason = RoomMergePair.GetOwnWallRejectionReason(vertical, vertical, Mm(newPerpMm), context.Own, DimLineStyles.CrossMerge);

        Assert.Equal(rejected, reason is not null);
    }

    [Fact]
    public void ColumnWithoutOwnIdDoesNotConstrainAnotherLine()
    {
        DimLineContext context = ContextWithColumn(0, 1000);

        Assert.Null(RoomMergePair.GetOwnWallRejectionReason(Line(8, 0), Line(9, 0), Mm(9000), context.Own, DimLineStyles.CrossMerge));
    }
}
