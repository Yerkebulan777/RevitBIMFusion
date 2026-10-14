using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CombinedMergeTests
{
    [Theory]
    [InlineData(1000, 1)]
    [InlineData(1001, 2)]
    public void CollinearPairsKeepAlongGapLimitWithoutMinimumScore(double gapMm, int count)
    {
        double saved = DimensionThresholds.MergeMinScore;
        try
        {
            DimensionThresholds.MergeMinScore = 100;
            Assert.Equal(count, RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000 + gapMm, 2000 + gapMm)], Context()).Count);
        }
        finally
        {
            DimensionThresholds.MergeMinScore = saved;
        }
    }

    [Fact]
    public void CollinearAndWiderPairsCompeteInTheSameQueue()
    {
        double saved = DimensionThresholds.MergeMinScore;
        try
        {
            DimensionThresholds.MergeMinScore = 0;
            var references = new DimensionReferenceCounter
            {
                PackingResult = line => line.OwnBoundaryElementIds.Any(id => id.Value == 3) ? new(1, 1, 1) : new(7, 0, 0),
            };
            DimLineJournal.Lines.Clear();
            List<DimLine> merged = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000), Line(3, 0, 1000, 1500)], Context(references));
            Assert.Single(merged);
            Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
            Assert.Contains(DimLineJournal.Lines, text => text.Contains("alt #2"));
        }
        finally
        {
            DimensionThresholds.MergeMinScore = saved;
        }
    }

    // Коэффициент o: два соседа с одинаковым охватом, у соседа с меньшим TraceId (#2) линия лишь стыкуется торцом, у #3 лежит над головой.
    // Без o счёт равный и победил бы #2 (меньший TraceId); с o побеждает #3.
    [Fact]
    public void StackedNeighbourBeatsEndToEndNeighbourByOverlap()
    {
        double savedMin = DimensionThresholds.MergeMinScore;
        double savedComponent = DimensionThresholds.MergeComponentMinScore;
        try
        {
            DimensionThresholds.MergeMinScore = 0;
            DimensionThresholds.MergeComponentMinScore = 0;
            DimLineJournal.Lines.Clear();
            RoomLineMerger.Merge([Line(1, 0, 4000), Line(2, 4000, 8000, 500), Line(3, 0, 4000, 500)], Context());
            Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
        }
        finally
        {
            DimensionThresholds.MergeMinScore = savedMin;
            DimensionThresholds.MergeComponentMinScore = savedComponent;
        }
    }

    private static DimLineContext Context(DimensionReferenceCounter? references = null) => new(new View(), references ?? new(), [], [], new TraceIds());

    private static DimLine Line(int id, double from, double to, double offsetMm = 0) => new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(from), UnitManager.MmToFoot(to), UnitManager.MmToFoot(offsetMm), [])
    {
        TraceId = id,
        Weight = BoundaryWeight.Brickwork,
        OwnBoundaryElementIds = [new ElementId(id)],
    };
}