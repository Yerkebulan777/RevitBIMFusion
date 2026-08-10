using Xunit;

namespace GeometryUtils.Tests;

/// <summary>
/// Тесты <see cref="WallContourSegmentMerger"/> — слияние коллинеарных осевых участков.
/// Покрывает: коллинеарное слияние, мост через зазор (колонна), отсев по Δperp,
/// канонизацию встречных направлений, пустой/одиночный ввод.
/// </summary>
public sealed class WallContourSegmentMergerTests
{
    // Боевые пороги (мм) из DimensionThresholds: ContourCollinearPerpMm / ContourCollinearGapMm.
    private const double MaxPerpGap = 500.0;
    private const double MaxAxialGap = 1500.0;
    private const double Tolerance = 1e-9;

    private static WallContourSourceSegment Seg(
        long id, double x1, double y1, double x2, double y2, double dx, double dy) =>
        new(id, new TopologyPoint(x1, y1), new TopologyPoint(x2, y2), new TopologyPoint(dx, dy));

    /// <summary>Два коллинеарных отрезка с зазором ≤ MaxAxialGap сливаются в один.</summary>
    [Fact]
    public void Merge_TwoCollinearWithSmallGap_MergedIntoOne()
    {
        // Две оси вдоль X: 0..1000 и 1200..2000 (зазор 200 ≤ 1500).
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(2, 1200, 0, 2000, 0, 1, 0)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        WallContourSourceSegment merged = Assert.Single(result);
        Assert.Equal(2000, merged.End.X, 6);
        Assert.Equal(0, merged.Start.X, 6);
    }

    /// <summary>Зазор вдоль оси &gt; MaxAxialGap → не сливаются, остаются двумя отрезками.</summary>
    [Fact]
    public void Merge_TwoCollinearWithLargeGap_StaySeparate()
    {
        // Зазор 2000 > 1500.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(2, 3000, 0, 4000, 0, 1, 0)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        Assert.Equal(2, result.Count);
    }

    /// <summary>Δperp &gt; MaxPerpGap → параллельные на разной высоте не сливаются.</summary>
    [Fact]
    public void Merge_ParallelBeyondPerpGap_StaySeparate()
    {
        // Две оси вдоль X, Δperp = 1000 > 500.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(2, 0, 1000, 1000, 1000, 1, 0)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        Assert.Equal(2, result.Count);
    }

    /// <summary>Встречные направления (0,1) и (0,−1) — одна и та же ось, канонизуются в один слой.</summary>
    [Fact]
    public void Merge_OppositeDirections_CanonicallySameAxis_Merged()
    {
        // Одна ось вверх (0,1), вторая — вниз (0,−1), обе на x=0, с малым зазором по Y.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 0, 1000, 0, 1),
            Seg(2, 0, 1200, 0, 200, 0, -1) // антипараллельна, но та же линия
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        WallContourSourceSegment merged = Assert.Single(result);
        // Общий охват по Y: от 0 до 1200 (зазор 200 внутри).
        double yMin = Math.Min(merged.Start.Y, merged.End.Y);
        double yMax = Math.Max(merged.Start.Y, merged.End.Y);
        Assert.Equal(0, yMin, 6);
        Assert.Equal(1200, yMax, 6);
    }

    /// <summary>Один входной сегмент → возвращается как есть.</summary>
    [Fact]
    public void Merge_SingleSegment_ReturnedAsIs()
    {
        List<WallContourSourceSegment> segments = [Seg(1, 0, 0, 1000, 0, 1, 0)];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        WallContourSourceSegment single = Assert.Single(result);
        Assert.Equal(1L, single.SourceId);
    }

    /// <summary>Пустой список → пустой результат.</summary>
    [Fact]
    public void Merge_EmptyList_ReturnsEmpty()
    {
        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            [], MaxPerpGap, MaxAxialGap, Tolerance);

        Assert.Empty(result);
    }

    /// <summary>null → ArgumentNullException.</summary>
    [Fact]
    public void Merge_NullSegments_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(() =>
            WallContourSegmentMerger.MergeCollinearOverlapping(null!, MaxPerpGap, MaxAxialGap, Tolerance));
    }

    /// <summary>Разные направления группируются по отдельным слоям — не перемешиваются.</summary>
    [Fact]
    public void Merge_PerpendicularDirections_SeparateLayers()
    {
        // Одна ось вдоль X, вторая вдоль Y — пересекаются в нуле, но не коллинеарны.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(2, 0, 0, 0, 1000, 0, 1)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        Assert.Equal(2, result.Count);
    }

    /// <summary>Каноническое направление бакета — у самого длинного сегмента, не у первого по порядку
    /// входа: короткий сегмент (id=1) идёт первым в списке, но с чуть отклонённым (в пределах бакета)
    /// направлением; длинный (id=2) — эталонно осевой. Итоговое направление должно быть точно (1,0).</summary>
    [Fact]
    public void Merge_ShortSegmentFirstWithSkewedDirection_AnchorsOnLongestDirection()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 100, 0, 0.9999, 0.0004), // короткий (100), направление чуть отклонено
            Seg(2, 200, 0, 5200, 0, 1, 0) // длинный (5000), эталонная ось
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        WallContourSourceSegment merged = Assert.Single(result);
        Assert.Equal(1, merged.WallDirection.X, 6);
        Assert.Equal(0, merged.WallDirection.Y, 6);
    }

    /// <summary>Perp-offset слоя — среднее, взвешенное по длине, а не смещение самого длинного члена:
    /// короткий выброс (200) на границе допуска не должен утаскивать линию к своему смещению сильнее,
    /// чем стоит его материал относительно длинного (5000) сегмента на y=0.</summary>
    [Fact]
    public void Merge_ShortOutlierWithinPerpGap_WeightedTowardLongerSegment()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 5000, 0, 1, 0),
            Seg(2, 5100, 400, 5300, 400, 1, 0) // Δperp = 400 ≤ 500
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeCollinearOverlapping(
            segments, MaxPerpGap, MaxAxialGap, Tolerance);

        WallContourSourceSegment merged = Assert.Single(result);
        double expectedY = ((0.0 * 5000) + (400.0 * 200)) / (5000 + 200);
        Assert.Equal(expectedY, merged.Start.Y, 6);
        Assert.Equal(expectedY, merged.End.Y, 6);
    }
}
