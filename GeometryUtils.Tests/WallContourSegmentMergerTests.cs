using GeometryUtils;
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
    // ContourParallelStubMaxDeg = 10° → sin(10°); ContourCollinearGapMm = 1500.
    private const double MaxArcTipGap = 1500.0;
    private static readonly double MaxArcTurnSin = Math.Sin(10.0 * Math.PI / 180.0);
    private const double Tolerance = 1e-9;

    private static WallContourSourceSegment Seg(
        long id, double x1, double y1, double x2, double y2, double dx, double dy) =>
        new(id, new TopologyPoint(x1, y1), new TopologyPoint(x2, y2), new TopologyPoint(dx, dy));

    private static WallContourSourceSegment Chord(long id, double x1, double y1, double x2, double y2)
    {
        var start = new TopologyPoint(x1, y1);
        var end = new TopologyPoint(x2, y2);
        TopologyPoint delta = end - start;
        TopologyPoint dir = delta / delta.Length;
        return new WallContourSourceSegment(id, start, end, dir);
    }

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

        var merged = Assert.Single(result);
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

        var merged = Assert.Single(result);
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

        var single = Assert.Single(result);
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
        Assert.Throws<ArgumentNullException>(() =>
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

    /// <summary>
    /// Три хорды одного SourceId, поворот &lt; 10°, tip-touch → один сегмент (ось longest).
    /// </summary>
    [Fact]
    public void MergeSameSourceArc_ThreeChordsSmallTurn_MergedIntoOne()
    {
        List<WallContourSourceSegment> segments =
        [
            Chord(7, 0, 0, 1000, 0),
            Chord(7, 1000, 0, 2500, 40),
            Chord(7, 2500, 40, 3200, 80)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
            segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

        WallContourSourceSegment merged = Assert.Single(result);
        Assert.Equal(7, merged.SourceId);
        double span = (merged.End - merged.Start).Length;
        Assert.True(span > 3100 && span < 3300, $"span={span}");
    }

    /// <summary>Tip-touch и малый угол, но разные SourceId — arc-chain не сливает.</summary>
    [Fact]
    public void MergeSameSourceArc_DifferentSourceIds_StaySeparate()
    {
        List<WallContourSourceSegment> segments =
        [
            Chord(1, 0, 0, 1000, 0),
            Chord(2, 1000, 0, 2000, 40)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
            segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

        Assert.Equal(2, result.Count);
    }

    /// <summary>Один SourceId, но поворот 90° (|sin|=1) &gt; stub — не одна цепочка.</summary>
    [Fact]
    public void MergeSameSourceArc_RightAngleSameId_StaySeparate()
    {
        List<WallContourSourceSegment> segments =
        [
            Chord(5, 0, 0, 1000, 0),
            Chord(5, 1000, 0, 1000, 1000)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
            segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

        Assert.Equal(2, result.Count);
    }

    /// <summary>Один SourceId и близкие торцы, но встречные направления — не одна цепочка.</summary>
    [Fact]
    public void MergeSameSourceArc_AntiparallelSameId_StaySeparate()
    {
        List<WallContourSourceSegment> segments =
        [
            Chord(5, 0, 0, 1000, 0),
            Chord(5, 2000, 0, 1000, 0)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
            segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

        Assert.Equal(2, result.Count);
    }

    /// <summary>Две разорванные группы одного SourceId остаются двумя цепочками.</summary>
    [Fact]
    public void MergeSameSourceArc_DisconnectedSameIdGroups_StaySeparate()
    {
        List<WallContourSourceSegment> segments =
        [
            Chord(5, 0, 0, 1000, 0),
            Chord(5, 1000, 0, 2000, 40),
            Chord(5, 4000, 0, 5000, 0),
            Chord(5, 5000, 0, 6000, 40)
        ];

        IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
            segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

        Assert.Equal(2, result.Count);
    }
}
