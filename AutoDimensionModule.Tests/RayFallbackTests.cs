using AutoDimensionModule.Core;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Ray-fallback РїСЂРёРІСЏР·РєРё (С€Р°Рі 6.4): РЅР°СЂСѓР¶РЅР°СЏ РЅРѕСЂРјР°Р»СЊ РїРµС‚Р»Рё + РІС‹Р±РѕСЂ Р±Р»РёР¶Р°Р№С€РµР№ СЃС‚РµРЅС‹ Р»СѓС‡РѕРј.
// Р РµРіСЂРµСЃСЃ РЅР° normalize-Р±Р°Рі: РЅР°РїСЂР°РІР»РµРЅРёРµ Р»СѓС‡Р° РЅРµ РЅРѕСЂРјР°Р»РёР·РѕРІР°Р»РѕСЃСЊ, РїРѕСЂРѕРі РїСЂРёС‘РјРєРё РјР°СЃС€С‚Р°Р±РёСЂРѕРІР°Р»СЃСЏ
// РґР»РёРЅРѕР№ РіСЂР°РЅРё (chord РІ С„СѓС‚Р°С…), Р° HalfWidth РІС‹С‡РёС‚Р°Р»СЃСЏ РІ С‡СѓР¶РёС… РµРґРёРЅРёС†Р°С….
public class RayFallbackTests
{
    private const double FtPerMm = 1.0 / 304.8;
    private const double ParallelEpsilon = 1e-9;

    private static readonly double MaxFaceDistance = Ft(DimensionThresholds.BoundaryIdRayMaxMm);
    private static readonly double PerpendicularSin = Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);

    private static double Ft(double mm) => mm * FtPerMm;

    private static TopologyPoint MmPt(double xMm, double yMm) => new(Ft(xMm), Ft(yMm));

    // РЎС‚РµРЅР° РІРґРѕР»СЊ X: РѕСЃСЊ РЅР° y=axisYmm, С‚РѕР»С‰РёРЅР° widthMm в†’ РіСЂР°РЅСЊ РЅР° y = axisYmm в€’ widthMm/2.
    private static RayAxis WallAlongX(double axisYmm, double widthMm) => new(
        MmPt(-20000, axisYmm), new TopologyPoint(1, 0), Ft(40000), Ft(widthMm / 2));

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
        // 6-РјРµС‚СЂРѕРІР°СЏ РіСЂР°РЅСЊ: Р±РµР· Normalize РЅР°РїСЂР°РІР»РµРЅРёРµ РІ С„СѓС‚Р°С… ~19.7 Рё РїРѕСЂРѕРі РїСЂРёС‘РјРєРё Р»СѓС‡Р° СЂР°СЃРїРѕР»Р·Р°Р»СЃСЏ.
        TopologyPoint normal = RayCast.OutwardNormal(MmPt(6000, 0), ccwLoop: true);
        Assert.Equal(1, normal.Length, 6);
    }

    [Fact]
    public void NearestFaceAxisHitsOwnWallWithinCap()
    {
        RayAxis wall = WallAlongX(axisYmm: 400, widthMm: 400);
        int index = RayCast.NearestFaceAxis(
            MmPt(0, 0), new TopologyPoint(0, 1), new[] { wall }, MaxFaceDistance, PerpendicularSin, ParallelEpsilon, out double faceDistance);
        Assert.Equal(0, index);
        Assert.Equal(Ft(200), faceDistance, 4);
    }

    [Fact]
    public void NearestFaceAxisMissesWallBeyondCap()
    {
        // Р“СЂР°РЅСЊ РЅР° 500 РјРј вЂ” РґР°Р»СЊС€Рµ BoundaryIdRayMaxMm (300 РјРј): РїСЂРёРЅРёРјР°РµС‚СЃСЏ С‚РѕР»СЊРєРѕ СЃРІРѕСЏ СЃС‚РµРЅР°.
        RayAxis wall = WallAlongX(axisYmm: 600, widthMm: 200);
        int index = RayCast.NearestFaceAxis(
            MmPt(0, 0), new TopologyPoint(0, 1), new[] { wall }, MaxFaceDistance, PerpendicularSin, ParallelEpsilon, out _);
        Assert.Equal(-1, index);
    }

    [Fact]
    public void NearestFaceAxisPicksNearestWithinCap()
    {
        RayAxis near = WallAlongX(axisYmm: 300, widthMm: 400);
        RayAxis far = WallAlongX(axisYmm: 700, widthMm: 800);
        int index = RayCast.NearestFaceAxis(
            MmPt(0, 0), new TopologyPoint(0, 1), new[] { near, far }, MaxFaceDistance, PerpendicularSin, ParallelEpsilon, out double faceDistance);
        Assert.Equal(0, index);
        Assert.Equal(Ft(100), faceDistance, 4);
    }

    [Fact]
    public void NearestFaceAxisSkipsNonPerpendicular()
    {
        // РЎС‚РµРЅР° РІРґРѕР»СЊ Y РїР°СЂР°Р»Р»РµР»СЊРЅР° Р»СѓС‡Сѓ РЅР° СЃРµРІРµСЂ вЂ” РЅРµ С†РµР»СЊ.
        RayAxis wall = new(MmPt(100, -20000), new TopologyPoint(0, 1), Ft(40000), Ft(100));
        int index = RayCast.NearestFaceAxis(
            MmPt(0, 0), new TopologyPoint(0, 1), new[] { wall }, MaxFaceDistance, PerpendicularSin, ParallelEpsilon, out _);
        Assert.Equal(-1, index);
    }
}

