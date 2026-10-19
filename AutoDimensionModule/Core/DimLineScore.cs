using System.Globalization;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Счёт одной линии: сумма пяти коэффициентов (w a c d k; w ∈ [−0,5; 1] — среднее Gap и OwnWall, остальные ∈ [0; 1]), больше — лучше.
// Пишется в DimLine.Score; 10 сравнивает линии; 12 — только одинаковые наборы граней по точному Total. Пару двух линий оценивает DimPairScore.
// CrowdedCount — тесные размеры (DimensionReferenceDensity), больше нуля — линия критически плотная. Счёт без граней — 0.
internal readonly record struct DimLineScore(
    double Gap,
    double Area,
    double Center,
    double DensityStepMm,
    int CrowdedCount = 0,
    int CollisionCount = 0)
{
    internal const int MaxFaceGapMm = 5000;
    private const double MinGapMm = 500;
    private const double BestGapMm = 3000;
    private const double BestCenterMm = 1000;
    private const double MaxCenterMm = 10000;
    // Изопериметрическая площадь квадрата πS/4: 2,5 м² — 1, 25 м² — 0.
    private const double MinSquareM2 = 2.5;
    private const double MaxSquareM2 = 25;
    // Помещений нет — середина шкалы для площади и центра.
    internal const double Neutral = 0.5;
    // Коллизии — стены и колонны, которые линия режет: 1 при 1 и меньше, 0 при WorstCollisions и больше.
    internal const int WorstCollisions = 10;
    private const double ShortLineMm = 1000;
    private const double LongLineMm = 10000;
    private static readonly double GoldenRatioLn = Math.Log((1 + Math.Sqrt(5)) / 2);

    // Плотность граней: только 0 или 1. Критически плотная (IsCritical — тесные размеры есть) — 0, иначе 1.
    public double Density => IsCritical ? 0 : 1;

    // Линия критически плотная (DimensionReferenceDensity): коэффициент плотности d = 0.
    public bool IsCritical => CrowdedCount > 0;

    // Коллизии: 1 при 1 и меньше, 0 при WorstCollisions и больше, между — линейно.
    public double Collision => 1 - Ramp(CollisionCount, 1, WorstCollisions);

    // Своя стена: близость к самой дальней своей параллельной стене, −1…1. null — своих стен нет, WallFit = Gap.
    internal double? OwnWall { get; init; }

    // WallFit — положение относительно стен: среднее Gap (простор вперёд) и OwnWall (близость к своей стене).
    public double WallFit => OwnWall is double own ? (Gap + own) / 2 : Gap;

    // Total — пять базовых коэффициентов (w a c d k) и коэффициенты результата склейки: по нему идут пороги и сравнения 10/12.
    // Результат у линий вне склейки 11 равен 0, поэтому там Total — только базовые пять.
    public double Total => WallFit + Area + Center + Density + Collision + TextMargin + Proportion + Length;

    // Коэффициенты результата склейки 11: считаются для готовой линии в выбранной позиции оси, у остальных линий 0.
    internal double Proportion { get; init; }

    internal double Length { get; init; }

    // Ряды — только журнал и штраф TextMargin при ухудшении запаса.
    internal double DensityRows { get; init; }

    // Запас текста результата против худшего родителя при тех же препятствиях.
    internal double TextMargin { get; init; }

    internal static double OwnWallShare(double gapMm)
    {
        double best = DimensionThresholds.PairOwnWallBestGapMm;
        double penalty = DimensionThresholds.PairOwnWallPenaltyGapMm;
        return penalty <= best ? gapMm <= best ? 1 : -1 : 1 - 2 * Ramp(gapMm, best, penalty);
    }

    internal static double LengthShare(double lengthMm) => Ramp(lengthMm, ShortLineMm, LongLineMm);

    // Расстояния от линии до стен по обе стороны; единицы и порядок сторон не влияют.
    internal static double ProportionShare(double forwardGap, double backwardGap)
    {
        if (forwardGap <= 0 || backwardGap <= 0)
        {
            return 0;
        }

        double ratioLn = Math.Log(Math.Max(forwardGap, backwardGap) / Math.Min(forwardGap, backwardGap));
        // При равных глубинах отклонение равно ln(φ): центр получает половину балла.
        return 1 - Math.Min(1, Math.Abs(ratioLn - GoldenRatioLn) / (2 * GoldenRatioLn));
    }

    // Зазор до оси стены (WallAxisGapMm): int.MaxValue — стены по лучу нет, считается как MaxFaceGapMm. Зазор для счёта (ScoreGapMm) идёт мимо — в Of.
    internal static int GapMm(int wallGapMm) => wallGapMm == int.MaxValue ? MaxFaceGapMm : wallGapMm;

    // isoFtSq — средняя изопериметрическая площадь, null — помещений нет. centerShare — средний коэффициент центра, 0,5 если помещений нет.
    // density — шаг и тесные размеры граней (DimensionReferenceDensity.Measure).
    internal static DimLineScore Of(
        int wallGapMm,
        double? isoFtSq,
        double centerShare,
        DimensionReferenceDensity.Profile density)
        => new(
            Ramp(wallGapMm, MinGapMm, BestGapMm),
            isoFtSq is double iso ? AreaShare(iso) : Neutral,
            centerShare,
            density.StepMm,
            CrowdedCount: density.CrowdedCount);

    // Расстояние от центра помещения до линии: BestCenterMm и ближе — 1, MaxCenterMm и дальше — 0.
    internal static double CenterShare(double centerMm) => 1 - Ramp(centerMm, BestCenterMm, MaxCenterMm);

    private static double AreaShare(double isoFtSq)
        => 1 - Ramp(UnitManager.FootSqToMeterSq(isoFtSq), Math.PI / 4 * MinSquareM2, Math.PI / 4 * MaxSquareM2);

    internal static double Ramp(double value, double zeroAt, double oneAt)
        => Math.Max(0, Math.Min(1, (value - zeroAt) / (oneAt - zeroAt)));

    // > 0 — left, < 0 — right, 0 — ничья: |разность сумм| < DimLineScoreTieShare, остаются обе.
    public static int Compare(DimLineScore left, DimLineScore right)
    {
        double total = left.Total - right.Total;
        return Math.Abs(total) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(total);
    }

    // DIM.log: сумма, пять коэффициентов, шаг плотности; тесные — если есть.
    public override string ToString()
        => Format(Total) + " (" + Factors() + "; densityStep " + DimensionReferenceDensity.FormatMm(DensityStepMm)
            + (IsCritical ? " crowded " + CrowdedCount : "") + ")";

    // Отказ по порогу склейки: те же пять букв, без шага плотности.
    internal string Factors()
        => "w=" + Format(WallFit) + (OwnWall is double own ? "(g=" + Format(Gap) + ",o=" + Format(own) + ")" : "") + " + a=" + Format(Area)
            + " + c=" + Format(Center) + " + d=" + Format(Density)
            + " + k=" + Format(Collision);

    // Коэффициенты результата склейки; DensityRows — вне суммы.
    internal string ResultFactors()
        => "Proportion=" + Format(Proportion)
            + " + Length=" + Format(Length)
            + " + TextMargin=" + Format(TextMargin)
            + "; DensityRows=" + Format(DensityRows) + " (вне суммы)";

    // Текстовая часть результата в выбранной позиции оси: ряды (журнал) и запас против худшего родителя (PairTextPacking.MarginShare).
    internal DimLineScore WithText(double densityRows, double textMargin)
        => this with { DensityRows = densityRows, TextMargin = textMargin };

    // Геометрическая часть результата: длина линии и положение между стенами (нет стены по одному из лучей — Proportion 0).
    internal DimLineScore WithGeometry(double lengthMm, int forwardMm, int backwardMm)
        => this with
        {
            Length = LengthShare(lengthMm),
            Proportion = forwardMm == int.MaxValue || backwardMm == int.MaxValue ? 0 : ProportionShare(forwardMm, backwardMm),
        };

    // Базовый счёт без коэффициентов результата: так линия идёт дальше после склейки.
    internal DimLineScore WithoutResult() => this with { Proportion = 0, Length = 0, TextMargin = 0, DensityRows = 0 };

    // Сумма коэффициентов результата и их разбор для DIM.log.
    internal string ResultText() => Format(TextMargin + Proportion + Length) + " (" + ResultFactors() + ")";

    // Длины в логе — для сверки; это геометрия линий, не коэффициент Length.
    internal static string Trace(int leftId, int rightId, string pass, DimLineScore left, DimLineScore right, double leftLengthMm, double rightLengthMm)
    {
        int sign = Compare(left, right);
        char verdict = sign > 0 ? '>' : sign < 0 ? '<' : '=';
        string tie = sign == 0 ? " tie Δ" + Format(Math.Abs(left.Total - right.Total)) : "";
        return "#" + leftId + verdict + "#" + rightId + " " + pass + tie + " " + left + " / " + right
            + " len " + Format(leftLengthMm) + "/" + Format(rightLengthMm);
    }

    internal static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
