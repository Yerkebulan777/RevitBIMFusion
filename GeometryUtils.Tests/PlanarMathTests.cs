using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

/// <summary>
/// Тесты <see cref="PlanarMath"/> — примитивы, на которых стоят оба контурных алгоритма.
/// Здесь особенно важны методы, добавленные последними коммитами:
/// <see cref="PlanarMath.IsNearSegmentInterior"/> (коммит 8010f209),
/// <see cref="PlanarMath.SegmentsHaveAlongOverlap"/> (хорды дуг).
/// </summary>
public sealed class PlanarMathTests
{
    private const double Tolerance = 1e-9;

    [Fact]
    public void DistanceToLine_PointOffAxis_ReturnsPerpendicularDistance()
    {
        // Прямая вдоль X через origin (0,0), направление (1,0). Точка (5, 3) → расстояние 3.
        double distance = PlanarMath.DistanceToLine(new TopologyPoint(5, 3), new TopologyPoint(0, 0), new TopologyPoint(1, 0));
        Assert.Equal(3.0, distance, 9);
    }

    [Fact]
    public void LineIntersection_PerpendicularLines_ReturnsCrossing()
    {
        TopologyPoint? hit = PlanarMath.LineIntersection(
            new TopologyPoint(0, 0), new TopologyPoint(1, 0),
            new TopologyPoint(5, -2), new TopologyPoint(0, 1),
            Tolerance);

        Assert.NotNull(hit);
        Assert.Equal(5.0, hit.Value.X, 9);
        Assert.Equal(0.0, hit.Value.Y, 9);
    }

    [Fact]
    public void LineIntersection_ParallelLines_ReturnsNull()
    {
        TopologyPoint? hit = PlanarMath.LineIntersection(
            new TopologyPoint(0, 0), new TopologyPoint(1, 0),
            new TopologyPoint(0, 5), new TopologyPoint(1, 0),
            Tolerance);

        Assert.Null(hit);
    }

    [Fact]
    public void SignedArea_UnitSquareCCW_IsPositiveOne()
    {
        // Квадрат 1×1, обход CCW → +1.
        List<TopologyPoint> square =
        [
            new(0, 0),
            new(1, 0),
            new(1, 1),
            new(0, 1)
        ];

        Assert.Equal(1.0, PlanarMath.SignedArea(square), 9);
    }

    [Fact]
    public void SignedArea_CWTraversal_IsNegative()
    {
        // Тот же квадрат, обход CW → −1.
        List<TopologyPoint> square =
        [
            new(0, 0),
            new(0, 1),
            new(1, 1),
            new(1, 0)
        ];

        Assert.Equal(-1.0, PlanarMath.SignedArea(square), 9);
    }

    /// <summary>
    /// IsNearSegmentInterior: точка у внутренности отрезка (не у торцов) → true.
    /// Регрессия коммита 8010f209 («уточнено понятие торца»).
    /// </summary>
    [Fact]
    public void IsNearSegmentInterior_PointAtMiddle_ReturnsTrue()
    {
        // Отрезок 0..10000 вдоль X, точка посередине, чуть смещена перпендикулярно (< tolerance).
        bool result = PlanarMath.IsNearSegmentInterior(
            new TopologyPoint(5000, 0.05),
            new TopologyPoint(0, 0),
            new TopologyPoint(1, 0),
            10000,
            tolerance: 0.1);

        Assert.True(result);
    }

    /// <summary>IsNearSegmentInterior: точка у торца → false (это торец, не interior).</summary>
    [Fact]
    public void IsNearSegmentInterior_PointNearEndpoint_ReturnsFalse()
    {
        bool result = PlanarMath.IsNearSegmentInterior(
            new TopologyPoint(10, 0), // у start-торца
            new TopologyPoint(0, 0),
            new TopologyPoint(1, 0),
            10000,
            tolerance: 100);

        Assert.False(result);
    }

    /// <summary>IsNearSegmentInterior: нулевой отрезок → false (нет interior).</summary>
    [Fact]
    public void IsNearSegmentInterior_ZeroLengthSegment_ReturnsFalse()
    {
        bool result = PlanarMath.IsNearSegmentInterior(
            new TopologyPoint(0, 0),
            new TopologyPoint(0, 0),
            new TopologyPoint(1, 0),
            0,
            tolerance: 0.1);

        Assert.False(result);
    }

    /// <summary>IsNearSegmentBand: точка у торца в пределах perp — true (в отличие от Interior).</summary>
    [Fact]
    public void IsNearSegmentBand_PointNearEndpoint_ReturnsTrue()
    {
        bool result = PlanarMath.IsNearSegmentBand(
            new TopologyPoint(10, 0),
            new TopologyPoint(0, 0),
            new TopologyPoint(1, 0),
            10000,
            perpTolerance: 100,
            alongExtension: 100);

        Assert.True(result);
    }

    /// <summary>IsNearSegmentBand: вылет вдоль оси в пределах alongExtension — true.</summary>
    [Fact]
    public void IsNearSegmentBand_PointPastEndWithinAlong_ReturnsTrue()
    {
        bool result = PlanarMath.IsNearSegmentBand(
            new TopologyPoint(10050, 5),
            new TopologyPoint(0, 0),
            new TopologyPoint(1, 0),
            10000,
            perpTolerance: 10,
            alongExtension: 100);

        Assert.True(result);
    }

    /// <summary>IsNearSegmentBand: вылет дальше alongExtension — false.</summary>
    [Fact]
    public void IsNearSegmentBand_PointPastEndBeyondAlong_ReturnsFalse()
    {
        bool result = PlanarMath.IsNearSegmentBand(
            new TopologyPoint(10200, 0),
            new TopologyPoint(0, 0),
            new TopologyPoint(1, 0),
            10000,
            perpTolerance: 10,
            alongExtension: 100);

        Assert.False(result);
    }

    /// <summary>
    /// SegmentsHaveAlongOverlap: короткая хорда перекрывается вдоль длинной оси → true.
    /// Это базис отсечения параллельных хорд дуг (коммиты 6cc7bf59, 9f51a604).
    /// </summary>
    [Fact]
    public void SegmentsHaveAlongOverlap_ChordWithinAxisSpan_ReturnsTrue()
    {
        // Длинная ось 0..10000, короткая хорда 1000..2000 → проекция в пределах оси, overlap > 0.
        bool result = PlanarMath.SegmentsHaveAlongOverlap(
            new TopologyPoint(1000, 0),
            new TopologyPoint(2000, 0),
            new TopologyPoint(0, 0),
            new TopologyPoint(10000, 0),
            new TopologyPoint(1, 0),
            Tolerance);

        Assert.True(result);
    }

    /// <summary>SegmentsHaveAlongOverlap: хорда полностью вне оси → false.</summary>
    [Fact]
    public void SegmentsHaveAlongOverlap_ChordBeyondAxisSpan_ReturnsFalse()
    {
        // Длинная ось 0..1000, хорда 5000..6000 → перекрытия нет.
        bool result = PlanarMath.SegmentsHaveAlongOverlap(
            new TopologyPoint(5000, 0),
            new TopologyPoint(6000, 0),
            new TopologyPoint(0, 0),
            new TopologyPoint(1000, 0),
            new TopologyPoint(1, 0),
            Tolerance);

        Assert.False(result);
    }

    /// <summary>IsNearEndpoint: параметр у start (≤ extension) → true.</summary>
    [Fact]
    public void IsNearEndpoint_AtStart_ReturnsTrue()
    {
        Assert.True(PlanarMath.IsNearEndpoint(parameter: 50, length: 10000, extension: 500));
    }

    /// <summary>IsNearEndpoint: параметр в середине → false.</summary>
    [Fact]
    public void IsNearEndpoint_AtMiddle_ReturnsFalse()
    {
        Assert.False(PlanarMath.IsNearEndpoint(parameter: 5000, length: 10000, extension: 500));
    }

    /// <summary>IsWithinSegmentBand: параметр в пределах [−maxExtension, length+maxExtension] → true.</summary>
    [Fact]
    public void IsWithinSegmentBand_WithinExtendedRange_ReturnsTrue()
    {
        Assert.True(PlanarMath.IsWithinSegmentBand(parameter: -100, length: 10000, maxExtension: 500));
        Assert.True(PlanarMath.IsWithinSegmentBand(parameter: 10100, length: 10000, maxExtension: 500));
    }

    [Fact]
    public void IsWithinSegmentBand_BeyondExtendedRange_ReturnsFalse()
    {
        Assert.False(PlanarMath.IsWithinSegmentBand(parameter: -1000, length: 10000, maxExtension: 500));
        Assert.False(PlanarMath.IsWithinSegmentBand(parameter: 12000, length: 10000, maxExtension: 500));
    }

    /// <summary>SegmentsIntersect: классическое пересечение крестом → true.</summary>
    [Fact]
    public void SegmentsIntersect_CrossingSegments_ReturnsTrue()
    {
        bool result = PlanarMath.SegmentsIntersect(
            new TopologyPoint(0, 0), new TopologyPoint(10, 0),
            new TopologyPoint(5, -5), new TopologyPoint(5, 5),
            parallelEpsilon: Tolerance, tolerance: Tolerance);

        Assert.True(result);
    }

    /// <summary>SegmentsIntersect: коллинеарное перекрытие → true.</summary>
    [Fact]
    public void SegmentsIntersect_CollinearOverlap_ReturnsTrue()
    {
        bool result = PlanarMath.SegmentsIntersect(
            new TopologyPoint(0, 0), new TopologyPoint(10, 0),
            new TopologyPoint(5, 0), new TopologyPoint(15, 0),
            parallelEpsilon: Tolerance, tolerance: Tolerance);

        Assert.True(result);
    }

    /// <summary>SegmentsIntersect: непересекающиеся отрезки → false.</summary>
    [Fact]
    public void SegmentsIntersect_DisjointSegments_ReturnsFalse()
    {
        bool result = PlanarMath.SegmentsIntersect(
            new TopologyPoint(0, 0), new TopologyPoint(1, 0),
            new TopologyPoint(5, 5), new TopologyPoint(5, 10),
            parallelEpsilon: Tolerance, tolerance: Tolerance);

        Assert.False(result);
    }

    /// <summary>OrderContiguousSegments: цепочка 3 отрезов упорядочивается в одну компоненту.</summary>
    [Fact]
    public void OrderContiguousSegments_ThreeSegmentChain_ReturnsSingleOrderedComponent()
    {
        // Три отрезка, образующие ломаную: (0,0)-(1,0), (1,0)-(1,1), (1,1)-(2,1).
        // Переданы в произвольном порядке.
        List<PlanarSegment> segments =
        [
            new(new TopologyPoint(1, 1), new TopologyPoint(2, 1)),
            new(new TopologyPoint(0, 0), new TopologyPoint(1, 0)),
            new(new TopologyPoint(1, 0), new TopologyPoint(1, 1))
        ];

        List<ContiguousSegmentPlacement> chain = PlanarMath.OrderContiguousSegments(segments);

        Assert.Equal(3, chain.Count);
        // Все три индекса должны присутствовать ровно по разу.
        HashSet<int> indices = [.. chain.Select(p => p.Index)];
        Assert.Equal(3, indices.Count);
    }

    [Fact]
    public void OrderContiguousSegments_EmptyList_ReturnsEmpty()
    {
        Assert.Empty(PlanarMath.OrderContiguousSegments([]));
    }

    [Fact]
    public void OrderContiguousSegments_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PlanarMath.OrderContiguousSegments(null!));
    }

    /// <summary>OrderContiguousComponents: квадрат → одна компонента из 4 сторон.</summary>
    [Fact]
    public void OrderContiguousComponents_ClosedSquare_ReturnsOneComponentOfFour()
    {
        List<PlanarSegment> segments =
        [
            new(new TopologyPoint(0, 0), new TopologyPoint(10, 0)),
            new(new TopologyPoint(10, 10), new TopologyPoint(0, 10)),
            new(new TopologyPoint(10, 0), new TopologyPoint(10, 10)),
            new(new TopologyPoint(0, 10), new TopologyPoint(0, 0))
        ];

        List<List<ContiguousSegmentPlacement>> components = PlanarMath.OrderContiguousComponents(segments, maxEndpointGap: 1e-6);

        Assert.Single(components);
        Assert.Equal(4, components[0].Count);
    }

    /// <summary>OrderContiguousComponents: два далёких отрезка при малом gap → две компоненты.</summary>
    [Fact]
    public void OrderContiguousComponents_DisjointSegmentsWithGap_ReturnsTwoComponents()
    {
        List<PlanarSegment> segments =
        [
            new(new TopologyPoint(0, 0), new TopologyPoint(10, 0)),
            new(new TopologyPoint(1000, 0), new TopologyPoint(1010, 0))
        ];

        List<List<ContiguousSegmentPlacement>> components = PlanarMath.OrderContiguousComponents(segments, maxEndpointGap: 1.0);

        Assert.Equal(2, components.Count);
        Assert.All(components, static component => Assert.Single(component));
    }
}
