using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

/// <summary>
/// Тесты <see cref="SegmentMergePredicate"/> — общих предикатов слияния отрезков.
/// Эти тесты фиксируют семантику, на которую опираются оба merger'а
/// (<c>WallContourSegmentMerger</c> и <c>ParallelLineMerger</c>); любая правка предиката
/// должна проходить здесь, иначе оболочки разойдутся.
/// </summary>
public sealed class SegmentMergePredicateTests
{
    private const double Sin5Deg = 0.08716; // sin 5° — допуск merge линий помещений

    // ── AreParallel ────────────────────────────────────────────────────────

    [Fact]
    public void AreParallel_SameDirection_True()
    {
        Assert.True(SegmentMergePredicate.AreParallel(new TopologyPoint(1, 0), new TopologyPoint(1, 0), Sin5Deg));
    }

    [Fact]
    public void AreParallel_OppositeDirections_True()
    {
        // Двунаправленные оси: (1,0) и (−1,0) — одна прямая.
        Assert.True(SegmentMergePredicate.AreParallel(new TopologyPoint(1, 0), new TopologyPoint(-1, 0), Sin5Deg));
    }

    [Fact]
    public void AreParallel_Perpendicular_False()
    {
        // (1,0) и (0,1) — 90°, sin=1 >> Sin5Deg.
        Assert.False(SegmentMergePredicate.AreParallel(new TopologyPoint(1, 0), new TopologyPoint(0, 1), Sin5Deg));
    }

    [Fact]
    public void AreParallel_AtThirtyDegrees_False()
    {
        // 30° → sin=0.5, больше Sin5Deg.
        double s = Math.Sin(30.0 * Math.PI / 180.0);
        double c = Math.Cos(30.0 * Math.PI / 180.0);
        Assert.False(SegmentMergePredicate.AreParallel(new TopologyPoint(1, 0), new TopologyPoint(c, s), Sin5Deg));
    }

    [Fact]
    public void AreParallel_ToleranceIsParameter_ExactToleranceAllowed()
    {
        // Контурный merger передаёт ≈0 (exact); merger помещений — Sin5Deg.
        // Здесь проверяем, что одно и то же направление при разных допусках даёт разный результат.
        double s3 = Math.Sin(3.0 * Math.PI / 180.0);
        double c3 = Math.Cos(3.0 * Math.PI / 180.0);
        var a = new TopologyPoint(1, 0);
        var b = new TopologyPoint(c3, s3); // 3° от a

        Assert.True(SegmentMergePredicate.AreParallel(a, b, Sin5Deg));  // 3° < 5°
        Assert.False(SegmentMergePredicate.AreParallel(a, b, 0.0));     // exact → не параллельны
    }

    // ── WithinPerpGap ──────────────────────────────────────────────────────

    [Fact]
    public void WithinPerpGap_WithinThreshold_True()
    {
        Assert.True(SegmentMergePredicate.WithinPerpGap(100, 150, 100));
    }

    [Fact]
    public void WithinPerpGap_BeyondThreshold_False()
    {
        Assert.False(SegmentMergePredicate.WithinPerpGap(100, 250, 100));
    }

    [Fact]
    public void WithinPerpGap_AtThresholdBoundary_Inclusive()
    {
        // |Δ| ровно = threshold → ≤, true (граница включается).
        Assert.True(SegmentMergePredicate.WithinPerpGap(100, 200, 100));
    }

    [Fact]
    public void WithinPerpGap_NegativeOffsets_AbsoluteDifference()
    {
        // Знак не важен — модуль разности.
        Assert.True(SegmentMergePredicate.WithinPerpGap(-50, 50, 100));
    }

    // ── AlongConnected ─────────────────────────────────────────────────────
    // Эти тесты — критические: они фиксируют объединённую семантику двух прежних
    // инлайн-реализаций (WallContourSegmentMerger L127-129 и ParallelLineMerger L221-231).

    [Fact]
    public void AlongConnected_FullOverlap_True()
    {
        // A = [0,10], B = [2,8] — B внутри A.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 2, 8, gapThreshold: 100));
    }

    [Fact]
    public void AlongConnected_PartialOverlap_True()
    {
        // A = [0,10], B = [5,15] — перекрытие [5,10].
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 5, 15, gapThreshold: 100));
    }

    [Fact]
    public void AlongConnected_SmallGap_True()
    {
        // A = [0,10], B = [12,20] — зазор 2 ≤ 100.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 12, 20, gapThreshold: 100));
    }

    [Fact]
    public void AlongConnected_LargeGap_False()
    {
        // A = [0,10], B = [200,300] — зазор 190 > 100.
        Assert.False(SegmentMergePredicate.AlongConnected(0, 10, 200, 300, gapThreshold: 100));
    }

    [Fact]
    public void AlongConnected_AIsLeftOfB_Symmetric()
    {
        // Порядок аргументов не должен меняться: оба порядка — один результат.
        bool ab = SegmentMergePredicate.AlongConnected(0, 10, 12, 20, gapThreshold: 100);
        bool ba = SegmentMergePredicate.AlongConnected(12, 20, 0, 10, gapThreshold: 100);
        Assert.Equal(ab, ba);
        Assert.True(ab);
    }

    [Fact]
    public void AlongConnected_GapAtThresholdBoundary_Inclusive()
    {
        // Зазор ровно = threshold → ≤, true.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 110, 200, gapThreshold: 100));
    }

    [Fact]
    public void AlongConnected_ZeroGap_True()
    {
        // A = [0,10], B = [10,20] — касаются концами.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 10, 20, gapThreshold: 0));
    }
}
