using AutoDimensionModule.Core;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Ray-fallback привязки (шаг 6.4): наружная нормаль петли + выбор ближайшей стены лучом.
// Регресс на normalize-баг: направление луча не нормализовалось, порог приёмки масштабировался
// длиной грани (chord в футах), а HalfWidth вычитался в чужих единицах.
public class RayFallbackTests
{
    private const double FtPerMm = 1.0 / 304.8;
    private const double ParallelEpsilon = 1e-9;

    private static readonly double MaxFaceDistance = Ft(DimensionThresholds.BoundaryIdRayMaxMm);
    private static readonly double PerpendicularSin = Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);

    private static double Ft(double mm) => mm * FtPerMm;

    private static TopologyPoint MmPt(double xMm, double yMm) => new(Ft(xMm), Ft(yMm));

    // Стена вдоль X: ось на y=axisYmm, толщина widthMm → грань на y = axisYmm − widthMm/2.
    private static RayAxis WallAlongX(double axisYmm, double widthMm) => new(
        MmPt(-20000, axisYmm), new TopologyPoint(1, 0), Ft(40000), Ft(widthMm / 2));

    private static int NearestFaceAxis(RayAxis[] axes, TopologyPoint rayDirection, out double faceDistance)
    {
        int index = RayCast.NearestFaceAxis(
            MmPt(0, 0), rayDirection, axes, MaxFaceDistance, PerpendicularSin, ParallelEpsilon,
            out faceDistance, out _, out _);
        return index;
    }

    [Fact]
    public void OutwardNormalCcwIsToRightOfTravel()
    {
        TopologyPoint normal = RayCast.OutwardNormal(new TopologyPoint(1, 0), ccwLoop: true);
        Assert.Equal(0, normal.X, 4);
        Assert.Equal(-1, normal.Y, 4);
    }

    [Fact]
    public void OutwardNormalCwIsToLeftOfTravel()
    {
        TopologyPoint normal = RayCast.OutwardNormal(new TopologyPoint(1, 0), ccwLoop: false);
        Assert.Equal(0, normal.X, 4);
        Assert.Equal(1, normal.Y, 4);
    }

    [Fact]
    public void OutwardNormalLongChordIsNormalized()
    {
        // 6-метровая грань: без Normalize направление в футах ~19.7 и порог приёмки луча расползался.
        TopologyPoint normal = RayCast.OutwardNormal(MmPt(6000, 0), ccwLoop: true);
        Assert.Equal(1, normal.Length, 6);
    }

    [Fact]
    public void NearestFaceAxisHitsOwnWallWithinCap()
    {
        RayAxis wall = WallAlongX(axisYmm: 400, widthMm: 400);
        int index = NearestFaceAxis(new[] { wall }, new TopologyPoint(0, 1), out double faceDistance);
        Assert.Equal(0, index);
        Assert.Equal(Ft(200), faceDistance, 4);
    }

    [Fact]
    public void NearestFaceAxisMissesWallBeyondCap()
    {
        // Грань на 500 мм — дальше BoundaryIdRayMaxMm (300 мм): принимается только своя стена.
        RayAxis wall = WallAlongX(axisYmm: 600, widthMm: 200);
        int index = NearestFaceAxis(new[] { wall }, new TopologyPoint(0, 1), out _);
        Assert.Equal(-1, index);
    }

    [Fact]
    public void NearestFaceAxisPicksNearestWithinCap()
    {
        RayAxis near = WallAlongX(axisYmm: 300, widthMm: 400);
        RayAxis far = WallAlongX(axisYmm: 700, widthMm: 800);
        int index = NearestFaceAxis(new[] { near, far }, new TopologyPoint(0, 1), out double faceDistance);
        Assert.Equal(0, index);
        Assert.Equal(Ft(100), faceDistance, 4);
    }

    [Fact]
    public void NearestFaceAxisSkipsNonPerpendicular()
    {
        // Стена вдоль Y параллельна лучу на север — не цель.
        RayAxis wall = new(MmPt(100, -20000), new TopologyPoint(0, 1), Ft(40000), Ft(100));
        int index = NearestFaceAxis(new[] { wall }, new TopologyPoint(0, 1), out _);
        Assert.Equal(-1, index);
    }
}
