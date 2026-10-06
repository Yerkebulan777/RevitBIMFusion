using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionReferenceDensityTests
{
    // Критический шаг S, как по умолчанию.
    private const double S = 50;

    // Грани по длинам отрезков от 0.
    private static List<double> Faces(params double[] segmentsMm)
    {
        var along = new List<double> { 0 };
        foreach (double segment in segmentsMm)
        {
            along.Add(along[^1] + segment);
        }

        return along;
    }

    private static double StepOf(params double[] segmentsMm) => DimensionReferenceDensity.StepMm(Faces(segmentsMm));

    // Порог S = 50, как по умолчанию.
    private static int CrowdedOf(params double[] segmentsMm) => CrowdedAt(Faces(segmentsMm));

    private static int CrowdedAt(IReadOnlyList<double> alongMm) => DimensionReferenceDensity.Measure(alongMm, S).CrowdedCount;

    // Тесные и шаг одного расчёта при S = 50.
    private static DimensionReferenceDensity.Profile ProfileOf(params double[] segmentsMm) => DimensionReferenceDensity.Measure(Faces(segmentsMm), S);

    // Правило 10 — RoomLineMerger.DenseWhy: null — склейка берётся, иначе причина отказа.
    // Отказ, только если склейка критически плотная, а ни одна линия пары ещё не была.
    private static string? DenseWhy(double[] joinedAlongMm, bool leftCritical, bool rightCritical)
        => RoomLineMerger.DenseWhy(DimensionReferenceDensity.Measure(joinedAlongMm, S), leftCritical, rightCritical);

    private static double[] RoundTrip(double startMm, params double[] alongMm)
        => [.. alongMm.Select(mm => UnitManager.FootToMm(UnitManager.MmToFoot(startMm + mm)))];

    // Плотный ряд — n размеров подряд, средняя длина короче n · 50: один < 50, два < 100, три < 150, … семь < 350.
    // Ровно на границе — не плотный. Тесные — размеры плотных рядов. 150, 100, 150 — среднее 133 < 150.
    [Theory]
    [InlineData(new[] { 2000d, 49, 2000 }, 1)]
    [InlineData(new[] { 2000d, 50, 2000 }, 0)]
    [InlineData(new[] { 2000d, 99, 99, 2000 }, 2)]
    [InlineData(new[] { 2000d, 100, 100, 2000 }, 0)]
    [InlineData(new[] { 2000d, 149, 120, 149, 2000 }, 3)]
    [InlineData(new[] { 2000d, 150, 100, 150, 2000 }, 3)]
    [InlineData(new[] { 2000d, 150, 150, 150, 2000 }, 0)]
    [InlineData(new[] { 2000d, 199, 199, 199, 199, 2000 }, 4)]
    [InlineData(new[] { 2000d, 249, 249, 249, 249, 249, 2000 }, 5)]
    [InlineData(new[] { 2000d, 250, 250, 250, 250, 250, 2000 }, 0)]
    [InlineData(new[] { 2000d, 299, 299, 299, 299, 299, 299, 2000 }, 6)]
    [InlineData(new[] { 2000d, 300, 300, 300, 300, 300, 300, 2000 }, 0)]
    [InlineData(new[] { 2000d, 349, 349, 349, 349, 349, 349, 349, 2000 }, 7)]
    [InlineData(new[] { 2000d, 350, 350, 350, 350, 350, 350, 350, 2000 }, 0)]
    public void RowIsDenseOnlyWhenAverageBelowNTimesCriticalStep(double[] segmentsMm, int crowded) =>
        Assert.Equal(crowded, CrowdedOf(segmentsMm));

    // Шаг < S ⇔ есть тесные: оба из одного расчёта.
    [Theory]
    [InlineData(new[] { 2000d, 149, 120, 149, 2000 })]
    [InlineData(new[] { 2000d, 150, 150, 150, 2000 })]
    [InlineData(new[] { 40d, 900, 100, 100, 100 })]
    [InlineData(new[] { 40d })]
    [InlineData(new[] { 300d, 300, 300 })]
    public void StepBelowCriticalMeansCrowded(double[] segmentsMm)
    {
        DimensionReferenceDensity.Profile profile = ProfileOf(segmentsMm);
        Assert.Equal(profile.StepMm < S, profile.IsCritical);
    }

    // Два плотных участка, разделённые длинным: 40 и три по 100 — четыре тесных; 2000 не тесный.
    [Fact]
    public void SeparateDenseRowsAdd() => Assert.Equal(4, CrowdedOf(40, 2000, 100, 100, 100, 2000));

    // Длинный размер входит в ряд и поднимает среднее. 40, 900, 100, 100, 100 — среднее 248 < 250: плотный, 900 тоже тесный.
    // 40, 1000, 100, 100, 100 — 268: ряд из пяти не плотный, тесные — 40 и три по 100.
    [Fact]
    public void LongDimensionRaisesAverage()
    {
        Assert.Equal(5, CrowdedOf(40, 900, 100, 100, 100));
        Assert.Equal(4, CrowdedOf(40, 1000, 100, 100, 100));
    }

    // Длинный размер рядом с плотным рядом тесным не становится.
    [Fact]
    public void LongNeighbourIsNotCrowded() => Assert.Equal(3, CrowdedOf(2000, 140, 120, 140, 2000));

    // Восемь по 240 мм: каждое окно из семи плотное — тесные все восемь.
    [Fact]
    public void SlidingRowsCoverWholeDenseStretch() => Assert.Equal(8, CrowdedOf(240, 240, 240, 240, 240, 240, 240, 240));

    // Стена ровно 150 мм: грани из футов Revit с округлением до 0,001 мм. 150, 150, 150 (среднее ровно 150) не плотные
    // при любом положении на плане, 150, 149, 150 — плотные.
    [Theory]
    [InlineData(0)]
    [InlineData(402.9405)]
    [InlineData(31407.4495)]
    [InlineData(-28638.4565)]
    public void BoundaryHoldsAfterFeetRoundTrip(double startMm)
    {
        Assert.Equal(0, CrowdedAt(RoundTrip(startMm, 0, 150, 300, 450)));
        Assert.Equal(3, CrowdedAt(RoundTrip(startMm, 0, 150, 299, 449)));
    }

    // 10 отбрасывает склейку, только если критическая плотность появилась у неё.
    // Уже была у линии пары — не в счёт: две плотные (по 3 тесных) → склейка с 5, «да»; плотная и редкая → 4 тесных, «да».
    // Две не плотные: 2000, 120, 100 и 80, 120, 2000 → ряд 120, 100, 80, 120, «нет», dense (120, 100, 80, 120).
    // Два сплошных ряда через длинный: 40 и 100, 100, 100 → dense (40) (100, 100, 100).
    // Две не плотные: 900, 140, 140 и 140, 900 → три по 140, «нет»; 900, 140, 130 и 130, 120, 900 → 140, 130, 120, «нет».
    // 900, 150, 150 и 150, 150, 900 → три по 150: среднее ровно 150 — не плотная, «да».
    [Theory]
    [InlineData(new[] { 0d, 2000, 2120, 2220, 2300, 2400, 2520, 4520 }, true, true, null)]
    [InlineData(new[] { 0d, 2000, 2120, 2220, 2300, 2400, 2520, 4520 }, true, false, null)]
    [InlineData(new[] { 0d, 2000, 2120, 2220, 2300, 2420, 4420 }, true, false, null)]
    [InlineData(new[] { 0d, 2000, 2120, 2220, 2300, 2420, 4420 }, false, false, "dense (120, 100, 80, 120)")]
    [InlineData(new[] { 0d, 40, 2040, 2140, 2240, 2340 }, false, false, "dense (40) (100, 100, 100)")]
    [InlineData(new[] { 0d, 900, 1040, 1180, 1320, 2220 }, false, false, "dense (140, 140, 140)")]
    [InlineData(new[] { 0d, 900, 1040, 1170, 1290, 2190 }, false, false, "dense (140, 130, 120)")]
    [InlineData(new[] { 0d, 900, 1050, 1200, 1350, 2250 }, false, false, null)]
    public void GreedyJoinRefusesDensityOnlyWhenItAppears(double[] joinedAlongMm, bool leftCritical, bool rightCritical, string? why)
        => Assert.Equal(why, DenseWhy(joinedAlongMm, leftCritical, rightCritical));

    // Место ряда на линии не важно: тот же плотный ряд один, в начале, в середине и в конце среди 1500 — те же тесные и шаг.
    // 120, 100, 80, 100, 120 (среднее 104 < 250) — тесные пять; 1500 рядом не тесные: шесть подряд в среднем 337 ≥ 300, семь — 503 ≥ 350.
    // 60, 130 (среднее 95 < 100) — тесные два, шаг 47,5.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 3)]
    [InlineData(1, 1)]
    [InlineData(3, 0)]
    [InlineData(4, 4)]
    public void RowPositionOnLineDoesNotMatter(int longBefore, int longAfter)
    {
        double[] Line(params double[] row) => [.. Enumerable.Repeat(1500d, longBefore), .. row, .. Enumerable.Repeat(1500d, longAfter)];

        DimensionReferenceDensity.Profile five = ProfileOf(Line(120, 100, 80, 100, 120));
        Assert.Equal((5, 520d / 25), (five.CrowdedCount, five.StepMm));
        DimensionReferenceDensity.Profile two = ProfileOf(Line(60, 130));
        Assert.Equal((2, 47.5), (two.CrowdedCount, two.StepMm));
    }

    // Перебор: тесные — объединение всех рядов n = 1…MaxDimensionsInRow в любом месте линии со средним < n · 50; шаг — наименьшее среднее / n.
    // Зеркальная линия (ряды справа налево) даёт те же тесные и шаг.
    [Fact]
    public void MatchesBruteForceOverEveryRowAndMirror()
    {
        var random = new Random(20261006);
        for (int line = 0; line < 2000; line++)
        {
            double[] segments = new double[random.Next(1, 16)];
            for (int i = 0; i < segments.Length; i++)
            {
                segments[i] = random.Next(4) == 0 ? random.Next(500, 3000) : random.Next(0, 400);
            }

            var crowded = new HashSet<int>();
            double step = double.PositiveInfinity;
            for (int n = 1; n <= Math.Min(segments.Length, DimensionReferenceDensity.MaxDimensionsInRow); n++)
            {
                for (int start = 0; start + n <= segments.Length; start++)
                {
                    double mean = segments.Skip(start).Take(n).Average();
                    step = Math.Min(step, mean / n);
                    if (mean < n * S)
                    {
                        crowded.UnionWith(Enumerable.Range(start, n));
                    }
                }
            }

            DimensionReferenceDensity.Profile forward = ProfileOf(segments);
            DimensionReferenceDensity.Profile mirror = ProfileOf([.. Enumerable.Reverse(segments)]);
            bool same = crowded.Count == forward.CrowdedCount && forward.CrowdedCount == mirror.CrowdedCount
                && Math.Abs(step - forward.StepMm) < 1e-9 && Math.Abs(forward.StepMm - mirror.StepMm) < 1e-9;
            if (!same)
            {
                Assert.Fail(string.Join(", ", segments));
            }
        }
    }

    // Порог из параметра: при S = 40 те же 149, 120, 149 (среднее 139 ≥ 120) уже не плотные.
    [Fact]
    public void CrowdedFollowsCriticalStep() =>
        Assert.Equal(0, DimensionReferenceDensity.Measure(Faces(2000, 149, 120, 149, 2000), 40).CrowdedCount);

    // Ряд из трёх — среднее / 3: (140 + 120 + 140) / 9.
    [Fact]
    public void ThreeInRowGiveAverageOverThree() => Assert.Equal(400d / 9, StepOf(2000, 140, 120, 140, 2000), 9);

    // Пять по 240 мм — 48: плотнее, чем любые три из них (80).
    [Fact]
    public void LongerRunLowersStep() => Assert.Equal(48, StepOf(9000, 240, 240, 240, 240, 240, 9000), 9);

    // Больше семи размеров подряд не считается: восемь по 240 мм — 240 / 7, не 30 (240 / 8).
    [Fact]
    public void RunLongerThanSevenDoesNotCount() => Assert.Equal(240d / 7, StepOf(240, 240, 240, 240, 240, 240, 240, 240), 9);

    // Один короткий — ряд из одного: 40 мм.
    [Fact]
    public void SingleShortSegmentIsRun() => Assert.Equal(40, StepOf(2000, 40, 2000), 9);

    // Два по 90 мм — 45: плотнее одиночных 90. 60 и 120 — то же среднее 90, тот же шаг.
    [Fact]
    public void TwoInRowGiveAverageOverTwo()
    {
        Assert.Equal(45, StepOf(2000, 90, 90, 2000), 9);
        Assert.Equal(45, StepOf(2000, 60, 120, 2000), 9);
    }

    // Редкая линия: ряд из трёх — среднее / 3 = 6500 / 9 = 722 — далеко от 150.
    [Fact]
    public void SparseLineGivesLargeStep() => Assert.Equal(6500d / 9, StepOf(2000, 1500, 3000), 9);

    // Размер — целые мм: 150,4 и 149,6 — оба 150, среднее ровно 150, шаг ровно 50.
    [Fact]
    public void SegmentsRoundToWholeMm() => Assert.Equal(50, StepOf(150.4, 150, 149.6), 9);

    [Fact]
    public void OrderOfFacesDoesNotMatter() =>
        Assert.Equal(
            DimensionReferenceDensity.StepMm([0, 5000, 5100, 5200, 5300, 10000]),
            DimensionReferenceDensity.StepMm([5200, 10000, 0, 5300, 5100, 5000]));

    [Fact]
    public void CoincidentFacesAreZeroSegments()
    {
        Assert.Equal(0, DimensionReferenceDensity.StepMm([0, 0, 0, 0]));
        Assert.Equal(3, CrowdedAt([0, 0, 0, 0]));
    }

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new[] { 1500d })]
    public void FewerThanTwoFacesGiveInfinity(double[] along)
    {
        DimensionReferenceDensity.Profile profile = DimensionReferenceDensity.Measure(along, S);
        Assert.True(double.IsPositiveInfinity(profile.StepMm));
        Assert.Equal(0, profile.CrowdedCount);
    }

    [Fact]
    public void FormatMmIsWholeMmOrInfinity()
    {
        Assert.Equal("47", DimensionReferenceDensity.FormatMm(140d / 3));
        Assert.Equal("∞", DimensionReferenceDensity.FormatMm(double.PositiveInfinity));
    }

    [Fact]
    public void QueuePutsLargerAreaThenLessDenseFirst()
    {
        DimLine dense = Queued(1, 10, 500);
        DimLine small = Queued(2, 100, 10);
        DimLine none = Queued(3, 100);
        DimLine large = Queued(4, 100, 400);
        DimLine mixed = Queued(5, 100, 500, 5);
        DimLine noneLater = Queued(6, 100);
        DimLine largeDense = Queued(7, 10, 400);

        int[] order = [.. RoomLineMerger.QueueOrder([dense, small, none, large, mixed, noneLater, largeDense]).Select(static line => line.TraceId)];

        Assert.Equal([1, 4, 7, 2, 5, 3, 6], order);
    }

    // Правило 10: встречные нормали сдвига — порог плотности строже, в одну сторону — обычный.
    [Fact]
    public void OpposedShiftPairUsesStricterDensityStep()
    {
        DimLine up = new(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []);
        DimLine alsoUp = new(XYZ.BasisX, XYZ.BasisY, 2, 3, 0, []);
        DimLine down = new(XYZ.BasisX, -XYZ.BasisY, 2, 3, 0, []);

        Assert.Equal(DimensionThresholds.CriticalDensityStepMm, RoomLineMerger.DenseStepMm(up, alsoUp));
        Assert.Equal(DimensionThresholds.OpposedShiftDensityStepMm, RoomLineMerger.DenseStepMm(up, down));
        Assert.True(DimensionThresholds.OpposedShiftDensityStepMm > DimensionThresholds.CriticalDensityStepMm);
    }

    // 900, 120, 120, 900: два по 120 в среднем 120 ≥ 2 · 50 — при S = 50 не плотный, при строгом S = 100 (120 < 2 · 100) плотный.
    [Fact]
    public void StricterStepCatchesRowThatDefaultStepAllows()
    {
        List<double> faces = Faces(900, 120, 120, 900);

        Assert.Equal(0, DimensionReferenceDensity.Measure(faces, S).CrowdedCount);
        Assert.Equal(2, DimensionReferenceDensity.Measure(faces, DimensionThresholds.OpposedShiftDensityStepMm).CrowdedCount);
    }

    private static DimLine Queued(int trace, double stepMm, params double[] isoFtSq)
    {
        RoomRef[] rooms = [.. isoFtSq.Select((area, i) => new RoomRef(new ElementId(i + 1), area, XYZ.Zero))];
        return new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, rooms)
        {
            TraceId = trace,
            Score = new DimLineScore(0, 0, 0, 0, stepMm, 0),
        };
    }
}
