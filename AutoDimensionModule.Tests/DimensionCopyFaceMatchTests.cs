using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

/// <summary>Подбор грани цели по плоскости и перекрытию, оси без концов и пары сегментов для текста.</summary>
public class DimensionCopyFaceMatchTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;

    // Грань источника: плоскость along = 2 ft, поперёк линии от -6 до -1 ft (центр -3.5, полуширина 2.5).
    private static readonly CopyWitness _witness = new(1, IsGrid: false, Along: 2, Offset: -3.5, HalfSpan: 2.5);

    [Fact]
    public void FaceInSamePlaneWithOverlapIsSelected() =>
        Assert.Equal(0, DimensionCopyGeometry.SelectFace(_witness, [new(10, 2, -5, -2)], _tolerances));

    [Fact]
    public void ShorterWallOnAnotherFloorStillMatches()
    {
        // Стена цели короче и не доходит до центра грани источника: прежний якорь давал host-not-found.
        Assert.Equal(0, DimensionCopyGeometry.SelectFace(_witness, [new(10, 2, -1.5, -1)], _tolerances));
    }

    [Fact]
    public void FaceShiftedBeyondToleranceIsRejected() =>
        Assert.Equal(
            -1,
            DimensionCopyGeometry.SelectFace(_witness, [new(10, 2 + UnitManager.MmToFoot(350), -5, -2)], _tolerances));

    [Fact]
    public void ClosestPlaneBeatsLongerOverlapOfOppositeFace()
    {
        // Противоположная грань стены на 200 мм с большим перекрытием не должна побеждать точную грань.
        int chosen = DimensionCopyGeometry.SelectFace(
            _witness,
            [new(10, 2, -3, -2), new(11, 2 + UnitManager.MmToFoot(200), -6, -1)],
            _tolerances);

        Assert.Equal(0, chosen);
    }

    [Fact]
    public void NearestFacesAreOrderedByDistanceThenHostId()
    {
        CopyFacePlan[] faces = [new(12, 3, -5, -2), new(11, 3, -5, -2), new(10, 2.2, -5, -2), new(9, 4, 3, 8), new(8, 40, -5, -2)];

        List<int> order = DimensionCopyGeometry.OrderNearestFaces(2, -4, -3, radius: 5, faces);

        Assert.Equal([2, 1, 0], order);
    }

    [Fact]
    public void NearestFaceSidewaysWithinRadiusIsFound()
    {
        // Грань рядом с исходной, но без перекрытия поперёк линии (зазор 1 ft): в радиусе 5 она находится.
        List<int> order = DimensionCopyGeometry.OrderNearestFaces(2, -4, -3, radius: 5, [new(10, 2, -2, 0)]);

        Assert.Equal([0], order);
    }

    [Fact]
    public void UnsubstitutedIntervalsAreStillValidated()
    {
        CopyWitness[] ordered = [new(1, false, 0, 0), new(2, false, 1, 0), new(3, false, 2, 0, Substituted: true)];

        Assert.Equal(
            DimensionCopyStatus.Ready,
            DimensionCopyGeometry.ValidateMeasurements([1, 1], [1, 5], null, _tolerances, out _, ordered));
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateMeasurements([1, 1], [3, 1], null, _tolerances, out _, ordered));
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateMeasurements([1, 1], [1], null, _tolerances, out _, ordered));
        Assert.Equal(
            DimensionCopyStatus.SegmentMismatch,
            DimensionCopyGeometry.ValidateMeasurements([1, 1], [], null, _tolerances, out _, ordered));
    }

    [Fact]
    public void FaceInSamePlaneElsewhereIsRejected() =>
        Assert.Equal(-1, DimensionCopyGeometry.SelectFace(_witness, [new(10, 2, 3, 8)], _tolerances));

    [Fact]
    public void LargestOverlapWins()
    {
        int chosen = DimensionCopyGeometry.SelectFace(_witness, [new(10, 2, -2, -1), new(11, 2, -6, -1)], _tolerances);

        Assert.Equal(1, chosen);
    }

    [Fact]
    public void EqualCandidatesResolveByHostId()
    {
        int chosen = DimensionCopyGeometry.SelectFace(_witness, [new(12, 2, -6, -1), new(11, 2, -6, -1)], _tolerances);

        Assert.Equal(1, chosen);
    }

    [Fact]
    public void GridCrossesBeyondItsExtentWhenUnbounded()
    {
        CopyLinePlan line = CopyLinePlan.TryCreate(new XYZ(0, 0, 0), new XYZ(10, 0, 0), 1e-6)!.Value;

        double? along = DimensionCopyGeometry.CrossingAlong(line, new XYZ(4, 6, 0), new XYZ(0, 1, 0), 5, bounded: false);

        Assert.Equal(4, along);
    }

    [Fact]
    public void SegmentOriginsMatchRegardlessOfOrder()
    {
        int[]? map = DimensionCopyGeometry.MatchSegmentOrigins(
            [new XYZ(1, 0, 0), new XYZ(3, 0, 0), new XYZ(6, 0, 0)],
            [new XYZ(6, 0, 5), new XYZ(1, 0, 5), new XYZ(3, 0, 5)],
            _tolerances.PositionFt);

        Assert.Equal(new[] { 1, 2, 0 }, map);
    }

    [Fact]
    public void SegmentCountMismatchHasNoMap() =>
        Assert.Null(DimensionCopyGeometry.MatchSegmentOrigins(
            [new XYZ(1, 0, 0), new XYZ(3, 0, 0)],
            [new XYZ(1, 0, 0)],
            _tolerances.PositionFt));

    [Fact]
    public void FarSegmentOriginHasNoMap() =>
        Assert.Null(DimensionCopyGeometry.MatchSegmentOrigins(
            [new XYZ(1, 0, 0)],
            [new XYZ(2.5, 0, 0)],
            _tolerances.PositionFt));
}
