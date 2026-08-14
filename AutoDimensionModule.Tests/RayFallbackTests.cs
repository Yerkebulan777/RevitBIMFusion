using AutoDimensionModule.Core;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Ray-fallback привязки (шаг 6.4): выбор ближайшей стены лучом от середины кривой finish-контура.
// Направление луча — наружная нормаль из winding-механизма GeometryHelper (см. −ResolveRoomSideNormal);
// здесь тестируется сам выбор: порог BoundaryIdRayMaxMm, ближайшая ось, фильтр перпендикулярности.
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

    [Fact]
    public void NearestFaceAxisMirrorHitsWhenPrimaryMisses()
    {
        // Двойной fallback (RoomBoundaryCollector.ResolveByWallRay): стена южнее начала луча — прямое
        // направление «на север» промахивается (стена позади, distance < 0 отсекается RayHitDistance),
        // а зеркальное «на юг» попадает в допуск. Это и есть сигнал инверсии winding-нормали.
        RayAxis wall = WallAlongX(axisYmm: -400, widthMm: 400);
        int primaryIndex = NearestFaceAxis(new[] { wall }, new TopologyPoint(0, 1), out _);
        int mirrorIndex = NearestFaceAxis(new[] { wall }, new TopologyPoint(0, -1), out double mirrorFaceDistance);

        Assert.Equal(-1, primaryIndex);
        Assert.Equal(0, mirrorIndex);
        Assert.Equal(Ft(200), mirrorFaceDistance, 4);
    }
}
