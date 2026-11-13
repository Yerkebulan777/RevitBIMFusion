using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimLineMeasurementTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(0.6, 0.8)]
    [InlineData(-0.6, -0.8)]
    public void WitnessProjectionPreservesNativePrecision(double x, double y)
    {
        var along = new XYZ(x, y, 0);
        var normal = new XYZ(-y, x, 0);
        const double alongMm = 1000.000075648;
        const double lowMm = 2000.000075648;
        const double highMm = 3000.000075648;
        XYZ[] corners = [along * (alongMm / 304.8) + normal * (lowMm / 304.8), along * (alongMm / 304.8) + normal * (highMm / 304.8)];

        WitnessFact fact = DimLineMeasurement.CreateWitnessFact(corners, along, normal, 42, WitnessHost.Along);

        Assert.InRange(Math.Abs(fact.AlongMm - alongMm), 0, 1e-8);
        Assert.InRange(Math.Abs(fact.PerpMinMm - lowMm), 0, 1e-8);
        Assert.InRange(Math.Abs(fact.PerpMaxMm - highMm), 0, 1e-8);
        Assert.Equal(42, fact.HostId);
        Assert.Equal(WitnessHost.Along, fact.Host);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(0.6, 0.8)]
    [InlineData(-0.6, -0.8)]
    public void FaceCentersProduceSortedWorldFeetAndDensityInMillimeters(double x, double y)
    {
        var direction = new XYZ(x, y, 0);
        var normal = new XYZ(-y, x, 0);
        var line = new DimLine(direction, normal, 10, 15, 7, []);
        XYZ first = direction * 12 + normal * 8 + XYZ.BasisZ * 4;
        XYZ second = direction * 12.1 + normal * 9 + XYZ.BasisZ * 5;
        var counter = new DimensionReferenceCounter
        {
            Faces = _ => [new([second + normal, second - normal], 2, WitnessHost.Crossing), new([first + normal * 2, first - normal * 2], 1, WitnessHost.Along)],
        };

        DimLine measured = counter.MeasureAndScoreLine(line);

        Assert.Collection(measured.ReferenceAlongFt, value => Assert.Equal(12, value, 10), value => Assert.Equal(12.1, value, 10));
        // Владельцы граней сортируются вместе с позициями.
        Assert.Equal([1L, 2L], measured.ReferenceOwners.Select(static owner => owner.HostId));
        Assert.Equal(30, measured.Score!.Value.DensityStepMm);
        Assert.Equal(1, measured.Score.Value.CrowdedCount);
        Assert.Contains(measured.ReferenceFaces, face => face.HostId == 1 && Math.Abs(face.Z - 4) < 1e-10);
        Assert.Contains(measured.ReferenceFaces, face => face.HostId == 2 && Math.Abs(face.Z - 5) < 1e-10);
    }

    [Fact]
    public void IdentityUsesHostAndWholeCentroidWhileGridOnlyContributesPosition()
    {
        var counter = new DimensionReferenceCounter
        {
            Faces = _ =>
            [
                new([new XYZ(12, 6, 4), new XYZ(12, 8, 4)], 42, WitnessHost.Crossing),
                new([new XYZ(12, 5, 4), new XYZ(12, 9, 4)], 42, WitnessHost.Along),
                new([new XYZ(12, 7, 4)], 43, WitnessHost.Crossing),
                new([new XYZ(12, 7, 5)], 42, WitnessHost.Crossing),
                new([new XYZ(12, 8, 4)], 42, WitnessHost.Crossing),
                new([new XYZ(12.5, 7, 4)], 42, WitnessHost.Crossing),
                new([new XYZ(13, 7, 4)], 99, WitnessHost.Grid),
            ],
        };

        DimLine measured = counter.MeasureAndScoreLine(Line());

        Assert.Equal([12.0, 12, 12, 12, 12, 12.5, 13], measured.ReferenceAlongFt);
        Assert.Equal(5, measured.ReferenceFaces.Count);
        Assert.Contains(new FaceKey(42, 12, 7, 4), measured.ReferenceFaces);
        Assert.Contains(new FaceKey(43, 12, 7, 4), measured.ReferenceFaces);
        Assert.Contains(new FaceKey(42, 12, 7, 5), measured.ReferenceFaces);
        Assert.Contains(new FaceKey(42, 12, 8, 4), measured.ReferenceFaces);
        Assert.Contains(new FaceKey(42, 12.5, 7, 4), measured.ReferenceFaces);
        Assert.DoesNotContain(measured.ReferenceFaces, face => face.HostId == 99);
        // Four zero dimensions are under 30 mm and ignored; the two of 152 mm form the short row: 304 / 2.
        Assert.Equal(152, measured.Score!.Value.DensityStepMm, 9);
    }

    [Fact]
    public void AcquiredCollisionsReachLineScore()
    {
        var counter = new DimensionReferenceCounter { CollisionCount = 6, Faces = _ => [] };

        DimLine measured = counter.MeasureAndScoreLine(Line());

        Assert.Equal(6, measured.Score!.Value.CollisionCount);
        Assert.Equal(-0.2, measured.Score.Value.Collision, 10);
    }

    [Fact]
    public void MissingGeometryClearsStaleFactsAndPenalizesUnknownCollisions()
    {
        DimLine line = Line() with { AlongMax = 10, ReferenceAlongFt = [12], ReferenceFaces = [new(42, 12, 7, 4)] };
        var counter = new DimensionReferenceCounter { Faces = _ => throw new InvalidOperationException("Invalid geometry must not acquire faces") };

        DimLine measured = counter.MeasureAndScoreLine(line);

        Assert.Empty(measured.ReferenceAlongFt);
        Assert.Empty(measured.ReferenceFaces);
        Assert.Equal(DimLineScore.WorstCollisions, measured.Score!.Value.CollisionCount);
        Assert.Equal(-1, measured.Score.Value.Collision);
    }

    [Fact]
    public void NoAcquiredFacesReplaceStaleFactsWithoutInventingDensity()
    {
        DimLine line = Line() with { ReferenceAlongFt = [12], ReferenceFaces = [new(42, 12, 7, 4)] };
        var counter = new DimensionReferenceCounter { Faces = _ => [] };

        DimLine measured = counter.MeasureAndScoreLine(line);

        Assert.Empty(measured.ReferenceAlongFt);
        Assert.Empty(measured.ReferenceFaces);
        Assert.True(double.IsPositiveInfinity(measured.Score!.Value.DensityStepMm));
        Assert.False(measured.Score.Value.IsCritical);
    }

    [Fact]
    public void FreshCollectsFacesAfterStrippingParallelWalls()
    {
        var counter = new DimensionReferenceCounter
        {
            Faces = line => [.. line.BoundaryRawIds.Select(id => new DimLineMeasurement.Face([new XYZ(id, 0, 0)], id, WitnessHost.Crossing))],
        };
        PlanWallAxes.Axis[] walls = [new(XYZ.Zero, XYZ.BasisX, 20, 0, 1), new(XYZ.Zero, XYZ.BasisY, 20, 0, 2)];
        var context = new DimLineContext(new View(), counter, walls, [], new TraceIds());
        DimLine line = Line() with { OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)], PerpendicularOnly = true };

        DimLine measured = context.PrepareAndScoreLine(line);

        Assert.Equal(new FaceKey(2, 2, 0, 0), Assert.Single(measured.ReferenceFaces));
        Assert.Equal([2.0], measured.ReferenceAlongFt);
    }

    [Fact]
    public void MeasuredFaceSetsFeedSharedBonusAndLiveUniqueness()
    {
        var counter = new DimensionReferenceCounter
        {
            Faces = line =>
            [
                new([new XYZ(12, 7, 4)], 42, WitnessHost.Crossing),
                new([new XYZ(13, 7, 4)], line.TraceId, WitnessHost.Crossing),
                new([new XYZ(14, 7, 4)], 99, WitnessHost.Grid),
            ],
        };
        DimLine left = counter.MeasureAndScoreLine(Line() with { TraceId = 1 });
        DimLine right = counter.MeasureAndScoreLine(Line() with { TraceId = 2 });
        var usage = new FaceUsage();
        usage.Add(left.ReferenceFaces);
        usage.Add(right.ReferenceFaces);

        Assert.Equal(0, DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces));
        Assert.Equal(0, usage.CalculateUniqueShare(left.ReferenceFaces, left.ReferenceFaces, []));
        usage.Remove(right.ReferenceFaces);
        Assert.Equal(1, usage.CalculateUniqueShare(left.ReferenceFaces, left.ReferenceFaces, []));
    }

    private static DimLine Line() => new(XYZ.BasisX, XYZ.BasisY, 10, 15, 7, []);
}
