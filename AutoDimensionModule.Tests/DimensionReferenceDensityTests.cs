using AutoDimensionModule.Core;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionReferenceDensityTests
{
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

    private static int CrowdedAt(IReadOnlyList<double> alongMm) => CrowdedSet(alongMm).Count;

    private static IReadOnlyCollection<string> CrowdedSet(IReadOnlyList<double> alongMm) => DimensionReferenceDensity.Measure(alongMm, 50).Crowded;

    // Правило 10 — то же, что зовёт RoomLineMerger.DenseMiss: тесных у склейки не больше, чем разных тесных у пары.
    // Ключ грани — её положение: общая грань пары — одно число.
    private static bool JoinTaken(double[] left, double[] right, double[] joined)
        => !DimensionReferenceDensity.Worsens(CrowdedSet(joined), CrowdedSet(left), CrowdedSet(right), out _);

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
    [InlineData(new[] { 2000d, 150, 120, 150, 2000 }, 3)]
    [InlineData(new[] { 2000d, 150, 100, 150, 2000 }, 3)]
    [InlineData(new[] { 2000d, 150, 150, 150, 2000 }, 0)]
    [InlineData(new[] { 2000d, 60, 130, 2000 }, 2)]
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
        DimensionReferenceDensity.Profile profile = DimensionReferenceDensity.Measure(Faces(segmentsMm), 50);
        Assert.Equal(profile.StepMm < 50, profile.CrowdedCount > 0);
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

    // Внутренний ряд 120, 100, 80, 100, 120 — среднее 104 < 250: тесные все пять, края не нужны.
    // 1500 по краям не тесные: шесть подряд в среднем 337 ≥ 300, семь — 503 ≥ 350.
    [Fact]
    public void InnerRowIsCrowdedWithoutLongEnds()
    {
        IReadOnlyCollection<string> crowded = CrowdedSet(Faces(1500, 120, 100, 80, 100, 120, 1500));
        Assert.Equal(5, crowded.Count);
        Assert.DoesNotContain("0|1500", crowded);
        Assert.DoesNotContain("2020|3520", crowded);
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

    // 10 склеивает, если тесных у склейки не больше, чем разных тесных у пары.
    // Рисунок: общая стена в торце. Верхняя 2000, 120, 100, 80 и нижняя 80, 100, 120, 2000 — по 3 тесных, 80 у стены общий:
    // разных у пары 5. Склейка 2000, 120, 100, 80, 100, 120, 2000 — 5 ≤ 5 (перекрытые ряды — каждый размер один раз), берётся. Шаг при этом хуже (21 против 33), поэтому сравниваются тесные.
    [Fact]
    public void SharedWallEndJoinOfDenseLinesAddsNoCrowded()
    {
        double[] top = [0, 2000, 2120, 2220, 2300];
        double[] bottom = [2220, 2300, 2400, 2520, 4520];
        double[] joined = [0, 2000, 2120, 2220, 2300, 2400, 2520, 4520];
        Assert.Equal((3, 3, 5), (CrowdedAt(top), CrowdedAt(bottom), CrowdedAt(joined)));
        Assert.True(JoinTaken(top, bottom, joined));
        Assert.True(DimensionReferenceDensity.StepMm(joined) < DimensionReferenceDensity.StepMm(top));
    }

    // Плотная + 120 мм за стеной: ряд 120, 100, 80, 120 — 4 тесных > 3, склейки нет.
    [Fact]
    public void JoinAddingCrowdedIsRefused()
    {
        double[] top = [0, 2000, 2120, 2220, 2300];
        double[] tail = [2300, 2420, 4420];
        double[] joined = [0, 2000, 2120, 2220, 2300, 2420, 4420];
        Assert.Equal((3, 0, 4), (CrowdedAt(top), CrowdedAt(tail), CrowdedAt(joined)));
        Assert.False(JoinTaken(top, tail, joined));
    }

    // Общие тесные пары считаются один раз. Вложенная линия с теми же тремя тесными, склейка добавила ещё три в другом месте:
    // по сумме 6 ≤ 3 + 3 прошла бы, разных у пары 3 — 6 > 3, склейки нет.
    [Fact]
    public void SharedCrowdedOfPairCountOnce()
    {
        double[] outer = [0, 2000, 2120, 2220, 2300, 4300];
        double[] nested = [2000, 2120, 2220, 2300, 4300];
        double[] joined = [0, 2000, 2120, 2220, 2300, 4300, 4420, 4520, 4600, 6600];
        Assert.Equal((3, 3, 6), (CrowdedAt(outer), CrowdedAt(nested), CrowdedAt(joined)));
        Assert.True(DimensionReferenceDensity.Worsens(CrowdedSet(joined), CrowdedSet(outer), CrowdedSet(nested), out int pairCrowded));
        Assert.Equal(3, pairCrowded);
    }

    // Склейка может идти в обратную сторону: те же грани — те же тесные.
    [Fact]
    public void CrowdedKeysIgnoreLineDirection()
    {
        string[] keys = ["a", "b", "c", "d", "e"];
        double[] along = [0, 900, 1020, 1120, 1200];
        DimensionReferenceDensity.Face[] forward = [.. keys.Select((key, i) => new DimensionReferenceDensity.Face(along[i], key))];
        DimensionReferenceDensity.Face[] backward = [.. keys.Select((key, i) => new DimensionReferenceDensity.Face(-along[i], key))];
        IReadOnlyCollection<string> crowded = DimensionReferenceDensity.Measure(forward, 50).Crowded;
        Assert.Equal(3, crowded.Count);
        Assert.Equal(crowded.OrderBy(static key => key), DimensionReferenceDensity.Measure(backward, 50).Crowded.OrderBy(static key => key));
    }

    // Место ряда на линии не важно: тот же плотный ряд в начале, в середине и в конце — те же тесные и шаг.
    [Theory]
    [InlineData(new[] { 120d, 100, 80, 100, 120 })]
    [InlineData(new[] { 120d, 100, 80, 100, 120, 2000, 2000 })]
    [InlineData(new[] { 2000d, 120, 100, 80, 100, 120, 2000 })]
    [InlineData(new[] { 2000d, 2000, 120, 100, 80, 100, 120 })]
    [InlineData(new[] { 2000d, 2000, 2000, 2000, 120, 100, 80, 100, 120, 2000, 2000, 2000, 2000 })]
    public void RowPositionOnLineDoesNotMatter(double[] segmentsMm)
    {
        DimensionReferenceDensity.Profile profile = DimensionReferenceDensity.Measure(Faces(segmentsMm), 50);
        Assert.Equal(5, profile.CrowdedCount);
        Assert.Equal(520d / 25, profile.StepMm, 9);
    }

    // Один короткий ряд в любом месте длинной линии: 60, 130 (среднее 95 < 100) — два тесных, шаг 47,5.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public void ShortRowAnywhereOnLine(int longBefore)
    {
        double[] segments = [.. Enumerable.Repeat(1500d, longBefore), 60, 130, .. Enumerable.Repeat(1500d, 8 - longBefore)];
        DimensionReferenceDensity.Profile profile = DimensionReferenceDensity.Measure(Faces(segments), 50);
        Assert.Equal(2, profile.CrowdedCount);
        Assert.Equal(47.5, profile.StepMm, 9);
    }

    // Перебор: тесные — объединение всех рядов n = 1…7 в любом месте линии со средним < n · 50; шаг — наименьшее среднее / n.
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
            for (int start = 0; start < segments.Length; start++)
            {
                double total = 0;
                for (int end = start; end < Math.Min(segments.Length, start + 7); end++)
                {
                    total += segments[end];
                    int count = end - start + 1;
                    step = Math.Min(step, total / (count * count));
                    if (total / count < count * 50)
                    {
                        crowded.UnionWith(Enumerable.Range(start, count));
                    }
                }
            }

            DimensionReferenceDensity.Profile forward = DimensionReferenceDensity.Measure(Faces(segments), 50);
            DimensionReferenceDensity.Profile mirror = DimensionReferenceDensity.Measure(Faces([.. Enumerable.Reverse(segments)]), 50);
            string label = string.Join(", ", segments);
            Assert.True(crowded.Count == forward.CrowdedCount, label);
            Assert.True(Math.Abs(step - forward.StepMm) < 1e-9, label);
            Assert.True(forward.CrowdedCount == mirror.CrowdedCount, label);
            Assert.True(Math.Abs(forward.StepMm - mirror.StepMm) < 1e-9, label);
        }
    }

    // До склейки обе не плотные — после склейки плотной быть не должна, иначе склейки нет.
    // 900, 140, 140 и 140, 900 → три по 140: плотная, «нет».
    // Общая стена в торце: 900, 140, 130 и 130, 120, 900 → 140, 130, 120: плотная, «нет».
    // Общая стена в торце: 900, 150, 150 и 150, 150, 900 → три по 150: среднее ровно 150 — не плотная, «да».
    [Theory]
    [InlineData(new[] { 0d, 900, 1040, 1180 }, new[] { 1180d, 1320, 2220 }, new[] { 0d, 900, 1040, 1180, 1320, 2220 }, false)]
    [InlineData(new[] { 0d, 900, 1040, 1170 }, new[] { 1040d, 1170, 1290, 2190 }, new[] { 0d, 900, 1040, 1170, 1290, 2190 }, false)]
    [InlineData(new[] { 0d, 900, 1050, 1200 }, new[] { 1050d, 1200, 1350, 2250 }, new[] { 0d, 900, 1050, 1200, 1350, 2250 }, true)]
    public void SparsePairMustStaySparse(double[] left, double[] right, double[] joined, bool taken)
    {
        Assert.Equal(0, CrowdedAt(left) + CrowdedAt(right));
        Assert.Equal(!taken, CrowdedAt(joined) > 0);
        Assert.Equal(taken, JoinTaken(left, right, joined));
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
        DimensionReferenceDensity.Face[] faces = [.. new[] { "a", "b", "c", "d" }.Select(static key => new DimensionReferenceDensity.Face(0, key))];
        Assert.Equal(3, DimensionReferenceDensity.Measure(faces, 50).CrowdedCount);
    }

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new[] { 1500d })]
    public void FewerThanTwoFacesGiveInfinity(double[] along)
    {
        DimensionReferenceDensity.Profile profile = DimensionReferenceDensity.Measure(along, 50);
        Assert.True(double.IsPositiveInfinity(profile.StepMm));
        Assert.Equal(0, profile.CrowdedCount);
    }

    [Fact]
    public void FormatMmIsWholeMmOrInfinity()
    {
        Assert.Equal("47", DimensionReferenceDensity.FormatMm(140d / 3));
        Assert.Equal("∞", DimensionReferenceDensity.FormatMm(double.PositiveInfinity));
    }
}
