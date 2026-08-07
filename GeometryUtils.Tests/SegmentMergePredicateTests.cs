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
    public void AreParallel_SameDirection_True() => Assert.True(SegmentMergePredicate.AreParallel(new TopologyPoint(1, 0), new TopologyPoint(1, 0), Sin5Deg));

    [Fact]
    public void AreParallel_OppositeDirections_True() =>
        // Двунаправленные оси: (1,0) и (−1,0) — одна прямая.
        Assert.True(SegmentMergePredicate.AreParallel(new TopologyPoint(1, 0), new TopologyPoint(-1, 0), Sin5Deg));

    [Fact]
    public void AreParallel_Perpendicular_False() =>
        // (1,0) и (0,1) — 90°, sin=1 >> Sin5Deg.
        Assert.False(SegmentMergePredicate.AreParallel(new TopologyPoint(1, 0), new TopologyPoint(0, 1), Sin5Deg));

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
    public void WithinPerpGap_WithinThreshold_True() => Assert.True(SegmentMergePredicate.WithinPerpGap(100, 150, 100));

    [Fact]
    public void WithinPerpGap_BeyondThreshold_False() => Assert.False(SegmentMergePredicate.WithinPerpGap(100, 250, 100));

    [Fact]
    public void WithinPerpGap_AtThresholdBoundary_Inclusive() =>
        // |Δ| ровно = threshold → ≤, true (граница включается).
        Assert.True(SegmentMergePredicate.WithinPerpGap(100, 200, 100));

    [Fact]
    public void WithinPerpGap_NegativeOffsets_AbsoluteDifference() =>
        // Знак не важен — модуль разности.
        Assert.True(SegmentMergePredicate.WithinPerpGap(-50, 50, 100));

    // ── AlongConnected ─────────────────────────────────────────────────────
    // Эти тесты — критические: они фиксируют объединённую семантику двух прежних
    // инлайн-реализаций (WallContourSegmentMerger L127-129 и ParallelLineMerger L221-231).

    [Fact]
    public void AlongConnected_FullOverlap_True() =>
        // A = [0,10], B = [2,8] — B внутри A.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 2, 8, gapThreshold: 100));

    [Fact]
    public void AlongConnected_PartialOverlap_True() =>
        // A = [0,10], B = [5,15] — перекрытие [5,10].
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 5, 15, gapThreshold: 100));

    [Fact]
    public void AlongConnected_SmallGap_True() =>
        // A = [0,10], B = [12,20] — зазор 2 ≤ 100.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 12, 20, gapThreshold: 100));

    [Fact]
    public void AlongConnected_LargeGap_False() =>
        // A = [0,10], B = [200,300] — зазор 190 > 100.
        Assert.False(SegmentMergePredicate.AlongConnected(0, 10, 200, 300, gapThreshold: 100));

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
    public void AlongConnected_GapAtThresholdBoundary_Inclusive() =>
        // Зазор ровно = threshold → ≤, true.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 110, 200, gapThreshold: 100));

    [Fact]
    public void AlongConnected_ZeroGap_True() =>
        // A = [0,10], B = [10,20] — касаются концами.
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 10, 20, gapThreshold: 0));

    // ── ProjectInto ────────────────────────────────────────────────────────
    // Пересчёт в общий базис — то, без чего пороги WithinPerpGap/AlongConnected применять нельзя:
    // их аргументы измерены каждый по своей оси.

    private static readonly TopologyPoint AxisX = new(1, 0);
    private static readonly TopologyPoint AxisY = new(0, 1);

    /// <summary>Ось, повёрнутая на angleDeg, и её rot90 — ортонормированная пара (предусловие).</summary>
    private static (TopologyPoint Direction, TopologyPoint Perpendicular) Frame(double angleDeg)
    {
        double rad = angleDeg * Math.PI / 180.0;
        var direction = new TopologyPoint(Math.Cos(rad), Math.Sin(rad));

        return (direction, new TopologyPoint(-direction.Y, direction.X));
    }

    [Fact]
    public void ProjectInto_SameFrame_ReturnsInput()
    {
        (double alongMin, double alongMax, double perpOffset) =
            SegmentMergePredicate.ProjectInto(AxisX, AxisY, AxisX, AxisY, 10, 25, 7);

        Assert.Equal(10, alongMin, 9);
        Assert.Equal(25, alongMax, 9);
        Assert.Equal(7, perpOffset, 9);
    }

    [Fact]
    public void ProjectInto_ReversedDirection_ReturnsOrderedInterval()
    {
        // Ось item развёрнута на 180°: along-координаты меняют знак, интервал остаётся упорядоченным.
        (double alongMin, double alongMax, _) = SegmentMergePredicate.ProjectInto(
            AxisX, AxisY, new TopologyPoint(-1, 0), new TopologyPoint(0, -1), 10, 25, 0);

        Assert.Equal(-25, alongMin, 9);
        Assert.Equal(-10, alongMax, 9);
    }

    [Fact]
    public void ProjectInto_FarFromOrigin_RecoversRealPerpOffset()
    {
        // Отрезок в 328 фт (~100 м) от origin, его ось развёрнута на 1° относительно базиса.
        // Сырые PerpOffset обоих = 0, то есть разность 0 — «зазора нет», хотя середина отрезка
        // отстоит от оси базиса на (328 + 5) × sin 1° ≈ 5.8 фт (1.77 м). Ровно эта подмена
        // координаты расстоянием и рушила merge на моделях, отнесённых от начала координат.
        const double distance = 328.0;
        (TopologyPoint direction, TopologyPoint perpendicular) = Frame(1.0);

        (_, _, double perpOffset) = SegmentMergePredicate.ProjectInto(
            AxisX, AxisY, direction, perpendicular, distance, distance + 10, 0);

        Assert.Equal((distance + 5) * Math.Sin(1.0 * Math.PI / 180.0), Math.Abs(perpOffset), 6);
    }

    [Fact]
    public void ProjectInto_RotatedFrame_MatchesExplicitGeometry()
    {
        // Базис приёмника — оси координат: along = x точки, perp = y точки.
        // Отрезок: ось 30°, вдоль [0, 10], смещён на 4 по своему перпендикуляру (−sin30, cos30).
        //   начало = perp × 4                  = (−2.0000000, 3.4641016)
        //   конец  = dir × 10 + perp × 4       = ( 6.6602540, 8.4641016)
        (TopologyPoint direction, TopologyPoint perpendicular) = Frame(30.0);

        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            AxisX, AxisY, direction, perpendicular, 0, 10, 4);

        Assert.Equal(-2.0, alongMin, 6);
        Assert.Equal(6.6602540, alongMax, 6);

        // perp — по середине отрезка, отсюда потеря информации: у наклонённой оси концы дают разное
        // смещение (3.46 и 8.46). Модель «линия на постоянном perp» лоссовая по построению, поэтому
        // пересчёт не обратим — при рабочем допуске merge (5°) расхождение концов мало.
        Assert.Equal((3.4641016 + 8.4641016) / 2.0, perpOffset, 6);
    }
}
