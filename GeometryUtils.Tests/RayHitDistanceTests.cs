using Xunit;

namespace GeometryUtils.Tests;

/// <summary>
/// Тесты <see cref="PlanarMath.RayHitDistance"/> — поиска первой перпендикулярной стены
/// при удлинении конца room-линии (шаг 2c.6 <c>RoomLineWallExtender</c>).
/// </summary>
public sealed class RayHitDistanceTests
{
    private const double ParallelEpsilon = 1e-9;

    private static readonly TopologyPoint _right = new(1, 0);
    private static readonly TopologyPoint _up = new(0, 1);

    [Fact]
    public void PerpendicularWallAhead_ReturnsDistanceAlongRay()
    {
        // Луч из (0,0) вправо; стена — вертикальный отрезок от (5,−1) вверх на 2.
        double? hit = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), _right,
            new TopologyPoint(5, -1), _up, segmentLength: 2,
            ParallelEpsilon);

        Assert.Equal(5, hit!.Value, precision: 9);
    }

    [Fact]
    public void WallBehindRayOrigin_ReturnsNull()
    {
        // Стена на x = −5, луч смотрит в +X — позади старта.
        double? hit = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), _right,
            new TopologyPoint(-5, -1), _up, segmentLength: 2,
            ParallelEpsilon);

        Assert.Null(hit);
    }

    [Fact]
    public void IntersectionBeyondSegmentEnd_ReturnsNull()
    {
        // Прямая стены пересекает луч в (5,0), но сам отрезок идёт от y=10 вверх — мимо.
        double? hit = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), _right,
            new TopologyPoint(5, 10), _up, segmentLength: 2,
            ParallelEpsilon);

        Assert.Null(hit);
    }

    [Fact]
    public void ParallelWall_ReturnsNull()
    {
        // Стена сонаправлена лучу — пересечения нет.
        double? hit = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), _right,
            new TopologyPoint(5, 0), _right, segmentLength: 2,
            ParallelEpsilon);

        Assert.Null(hit);
    }

    [Fact]
    public void HitExactlyAtSegmentEndpoint_Included()
    {
        // Пересечение ровно в торце отрезка (alongSegment == 0) — попадание засчитывается.
        double? hit = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), _right,
            new TopologyPoint(5, 0), _up, segmentLength: 2,
            ParallelEpsilon);

        Assert.Equal(5, hit!.Value, precision: 9);
    }

    [Fact]
    public void NearestOfTwoWalls_IsSmallerDistance()
    {
        // Правило «первая попавшаяся»: вызывающий берёт min по стенам.
        double? near = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), _right,
            new TopologyPoint(3, -1), _up, segmentLength: 2,
            ParallelEpsilon);
        double? far = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), _right,
            new TopologyPoint(8, -1), _up, segmentLength: 2,
            ParallelEpsilon);

        Assert.True(near!.Value < far!.Value);
        Assert.Equal(3, near.Value, precision: 9);
    }

    [Fact]
    public void ReverseRayDirection_FindsWallOnOtherSide()
    {
        // Второй конец цепочки светит лучом в −X.
        double? hit = PlanarMath.RayHitDistance(
            new TopologyPoint(0, 0), new TopologyPoint(-1, 0),
            new TopologyPoint(-4, -1), _up, segmentLength: 2,
            ParallelEpsilon);

        Assert.Equal(4, hit!.Value, precision: 9);
    }
}
