using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

/// <summary>
/// Тесты <see cref="OutsideIntervalMerge"/> — локализация наружных участков оси по дискретным
/// пробам flood. Каждая проба покрывает отрезок длины length/n; подряд идущие true сливаются в интервал.
/// </summary>
public sealed class OutsideIntervalMergeTests
{
    private const double Tolerance = 1e-9;

    /// <summary>Один непрерывный наружный участок → один интервал [0, length].</summary>
    [Fact]
    public void FromRuns_AllTrue_ReturnsSingleFullInterval()
    {
        bool[] samples = [true, true, true];

        IReadOnlyList<(double From, double To)> intervals = OutsideIntervalMerge.FromRuns(samples, length: 6000.0);

        Assert.Single(intervals);
        Assert.Equal(0, intervals[0].From, 9);
        Assert.Equal(6000, intervals[0].To, 9);
    }

    /// <summary>Два разделённых наружных участка (середина внутри здания) → два интервала.</summary>
    [Fact]
    public void FromRuns_TwoRuns_ReturnsTwoIntervals()
    {
        // Стена 51 м с наружными концами, интерьерная середина — внутри. 6 проб, length=6000.
        // [1,1,0,0,1,1] → [(0,2000), (4000,6000)].
        bool[] samples = [true, true, false, false, true, true];

        IReadOnlyList<(double From, double To)> intervals = OutsideIntervalMerge.FromRuns(samples, length: 6000.0);

        Assert.Equal(2, intervals.Count);
        Assert.Equal(0, intervals[0].From, 9);
        Assert.Equal(2000, intervals[0].To, 9);
        Assert.Equal(4000, intervals[1].From, 9);
        Assert.Equal(6000, intervals[1].To, 9);
    }

    /// <summary>Все пробы false (стена целиком внутри) → нет ни одного интервала.</summary>
    [Fact]
    public void FromRuns_AllFalse_ReturnsEmpty()
    {
        bool[] samples = [false, false, false];

        IReadOnlyList<(double From, double To)> intervals = OutsideIntervalMerge.FromRuns(samples, length: 3000.0);

        Assert.Empty(intervals);
    }

    /// <summary>Одиночный пробел между сериями true не дробит соседние пробы.</summary>
    [Fact]
    public void FromRuns_SingleTrueAtEnd_ClosesRunAtLength()
    {
        // Последняя проба true — интервал должен закрыться на length, а не на (n-1)/n * length.
        bool[] samples = [false, false, true];

        IReadOnlyList<(double From, double To)> intervals = OutsideIntervalMerge.FromRuns(samples, length: 3000.0);

        Assert.Single(intervals);
        Assert.Equal(2000, intervals[0].From, 9);
        Assert.Equal(3000, intervals[0].To, 9);
    }

    /// <summary>Граничные случаи: пустой массив или length ≤ 0 → пусто (защита от деления).</summary>
    [Theory]
    [InlineData(new bool[0], 1000.0)]
    [InlineData(new[] { true, true }, 0.0)]
    public void FromRuns_Degenerate_ReturnsEmpty(bool[] samples, double length)
    {
        IReadOnlyList<(double From, double To)> intervals = OutsideIntervalMerge.FromRuns(samples, length);

        Assert.Empty(intervals);
    }
}
