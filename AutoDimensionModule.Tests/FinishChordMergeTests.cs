using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Xunit.Collection("DimLineJournal")]
public sealed class FinishChordMergeTests
{
    // 04: порог FinishCollinearMergeMm (30 мм) поперёк и вдоль включительно; 31 мм — две линии.
    [Theory]
    [InlineData(30, 0, 1)]
    [InlineData(31, 0, 2)]
    [InlineData(0, 30, 1)]
    [InlineData(0, 31, 2)]
    public void MergesWithinThirtyMmAcrossAndAlong(int gapMm, int perpMm, int expected)
    {
        List<DimLine> merged = RoomBoundaryFilter.MergeFinishChords(
            [Chord(1, 0, 1000, 0, BoundaryWeight.Brickwork), Chord(2, 1000 + gapMm, 2000, perpMm, BoundaryWeight.Brickwork)],
            Context());

        Assert.Equal(expected, merged.Count);
    }

    // Разный вес не склеивается: короткая хорда колонны не понижает вес хорды стены до 05.
    [Fact]
    public void DifferentWeightsStaySeparate()
    {
        List<DimLine> merged = RoomBoundaryFilter.MergeFinishChords(
            [Chord(1, 0, 250, 0, BoundaryWeight.Brickwork), Chord(2, 250, 280, 0, BoundaryWeight.Auxiliary)],
            Context());

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, static line => line.Weight == BoundaryWeight.Brickwork);
    }

    private static DimLineContext Context() => new(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());

    private static DimLine Chord(int trace, double along0, double along1, double yMm, BoundaryWeight weight)
        => new DimLine(
            new XYZ(1, 0, 0),
            new XYZ(0, 1, 0),
            Mm(along0),
            Mm(along1),
            Mm(yMm),
            [new RoomRef(new ElementId(10), 20, new XYZ(Mm(1000), Mm(500), 0))])
        {
            Weight = weight,
            TraceId = trace,
            OwnBoundaryElementIds = [new ElementId(trace)],
        }.WithScore([], 0);

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
