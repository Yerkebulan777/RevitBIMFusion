using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Умолчания. Settings перезаписывает их из AutoDimensionAlgorithm.xml в начале прогона.
internal static class DimensionThresholds
{
    // Сравнение толщин после MmToFoot.
    private const double WidthEpsilon = 1e-9;

    public static double PerimeterGridMarginMm { get; set; } = 1000.0;
    public static double PerimeterGridCellMm { get; set; } = 100.0;
    public static double PerimeterMinFacadeLengthMm { get; set; } = 300.0;
    // Слоёв пакета, включая наружную кожу flood.
    public static int PerimeterFacadeMaxWythes { get; set; } = 5;
    // Толстая (несущая) стена ≥ порога: слои за ней вглубь здания не берутся ни в пакет, ни в Id стороны.
    public static double PerimeterBearingWallMinMm { get; set; } = 200.0;

    public static double PerimeterOffsetMm { get; set; } = 900.0;
    // Контур — наружная грань крайней стены ≥ порога; тоньше грань не задаёт.
    // Тот же порог — несущая для выравнивания обшивки и слияния осей.
    public static double PerimeterContourGuideMinWidthMm { get; set; } = 30.0;
    // Короче порога — грань задаёт самая длинная подходящая стена.
    public static double PerimeterContourGuideMinLengthMm { get; set; } = 1000.0;
    public static double ContourCollinearPerpMm { get; set; } = 500.0;
    // Along-gap склейки коллинеарных: периметр и комнаты.
    public static double CollinearGapMm { get; set; } = 1000.0;
    public static double ContourFacadeExtendMaxMm { get; set; } = 5000.0;
    public static double ContourMinTurnSin { get; set; } = 0.5;
    // Короткий обрубок контура. Параллельность сторон — VectorHelper.ParallelAngle, 0,1°.
    public static double ContourParallelStubMaxDeg { get; set; } = 15.0;
    public static double ColumnAxisMinAspectRatio { get; set; } = 2.0;

    // Вес стены, первое совпадение (BoundaryWeightResolver): составная ≥ Insulation → Brickwork;
    // не составная ≤ Insulation → Insulation; ≤ InsulationLayers и один слой-прослойка → Insulation;
    // ≤ Brickwork и слоёв ≥ 2 → Brickwork; толще Insulation: пустой параметр или «кладка» → Brickwork,
    // «бетон» → Auxiliary; иначе Auxiliary.
    public static double InsulationByWidthMaxMm { get; set; } = 50.0;
    public static double InsulationLayersByWidthMaxMm { get; set; } = 100.0;
    public static double BrickworkByWidthMaxMm { get; set; } = 300.0;

    // Концы ближе порога — один угол после round-trip. Периметр и стыки Id.
    public const double CornerJoinMm = 3.0;
    // Квадрат на точке и полоса вокруг линии: на этом расстоянии ищутся стена и колонна.
    public static double ElementSearchMm { get; set; } = 150.0;
    // Сторона квадрата пробы хоста и дотягивания: линии помещений и периметральный контур.
    public static double RoomSquareMm { get; set; } = 100.0;
    public static double PerimeterSquareMm { get; set; } = 300.0;

    internal static int FinishProbePieceCount(double lengthMm, double stepMm)
    {
        if (stepMm <= 0 || lengthMm <= stepMm)
        {
            return 1;
        }

        return (int)Math.Round(lengthMm / stepMm, MidpointRounding.AwayFromZero);
    }

    // Угол Г закрывается всегда. Иначе больше порога — вставить ребро, меньше — коллинеарные на середину зазора.
    public static double IfcLoopGapMm { get; set; } = 500.0;
    // |Δperp| соседних рёбер IFC при зазоре < IfcLoopGapMm.
    public static double IfcLoopCollinearPerpMm { get; set; } = 50.0;
    // 04: хорды одного помещения склеиваются при |Δperp| и зазоре вдоль не больше порога.
    public static double FinishCollinearMergeMm { get; set; } = 30.0;
    // 05: торцы линий под углом [Min..Max]° на расстоянии ≤ порога сходятся в пересечение осей. Ровно порог берётся.
    public static double RoomCornerStitchMaxGapMm { get; set; } = 300.0;
    public static double RoomCornerStitchMinDeg { get; set; } = 30.0;
    public static double RoomCornerStitchMaxDeg { get; set; } = 120.0;
    public static double RoomInteriorStepMm { get; set; } = 50.0;
    public static double RoomPolygonProbeMm { get; set; } = 150.0;

    // Мин. длина ±X/±Y по весу. Диагональ — ×2. Invisible снимается всегда.
    public static double InsulationMinLengthMm { get; set; } = 50.0;
    public static double RoomHoleMinLengthMm { get; set; } = 100.0;
    public static double BrickworkMinLengthMm { get; set; } = 200.0;
    public static double AuxiliaryMinLengthMm { get; set; } = 300.0;

    public static double RoomOffsetBaseRightOrBelowMm { get; set; } = 500.0;
    public static double RoomOffsetBaseLeftOrAboveMm { get; set; } = 250.0;
    public static double RoomOffsetSmallAreaM2 { get; set; } = 5.0;
    public static double RoomOffsetMediumAreaM2 { get; set; } = 10.0;
    public static double RoomOffsetLargeAreaM2 { get; set; } = 15.0;
    public static double RoomOffsetSmallAxisGapMm { get; set; } = 1500.0;
    public static double RoomOffsetSmallAxisGapCorrectionMm { get; set; } = 50.0;
    public static double RoomOffsetMediumAxisGapMm { get; set; } = 3000.0;
    public static double RoomOffsetMediumAxisGapCorrectionMm { get; set; } = 100.0;
    public static double RoomOffsetLargeAxisGapMm { get; set; } = 5000.0;
    public static double RoomOffsetLargeAxisGapCorrectionMm { get; set; } = 150.0;
    public static double RoomOffsetShortLineMm { get; set; } = 1000.0;
    public static double RoomOffsetShortLineCorrectionMm { get; set; } = 150.0;
    public static double RoomOffsetShapeComplexityMin { get; set; } = 0.05;
    public static double RoomOffsetShapeCorrectionMm { get; set; } = 100.0;
    // Цели отверстия и WallAxisGapMm — строго толще; пересекающие линию стены в Id (10/09) — не тоньше.
    public static double WallAxisMinWidthMm { get; set; } = 30.0;
    // Хорда отделки, зазор до оси и зазор до грани: линия делится на равные части около этой длины.
    public static double AlongProbeStepMm { get; set; } = 1000.0;

    public static double ResolveRoomOffsetMm(double inwardNormalX, double inwardNormalY)
    {
        // Нормаль почти по оси несёт шум (у нормали вдоль X компонента Y ≈ 1e-9): без допуска её знак переключал базу 250 ↔ 500.
        bool rightOrBelow = inwardNormalX > SegmentMergePredicate.AlmostEqualTolerance
            || inwardNormalY < -SegmentMergePredicate.AlmostEqualTolerance;
        return rightOrBelow ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;
    }

    // Короче порога — поправка вычитается из сдвига. Ровно порог — без поправки.
    public static double ResolveRoomOffsetShortLineMm(double lengthMm)
        => lengthMm < RoomOffsetShortLineMm ? -RoomOffsetShortLineCorrectionMm : 0;

    // Площадь строго выше первой ступени, зазор и непрямоугольность включают равенство. Стены нет — без поправки.
    public static double ResolveRoomOffsetShapeCorrectionMm(double isoperimetricAreaM2, int wallAxisGapMm, double shapeComplexity)
        => wallAxisGapMm != int.MaxValue
            && isoperimetricAreaM2 > RoomOffsetSmallAreaM2
            && wallAxisGapMm >= RoomOffsetSmallAxisGapMm
            && shapeComplexity >= RoomOffsetShapeComplexityMin
                ? RoomOffsetShapeCorrectionMm : 0;

    // Старшая подходящая ступень, не сумма. int.MaxValue — стены нет.
    public static double ResolveRoomOffsetGapCorrectionMm(double isoperimetricAreaM2, int wallAxisGapMm)
    {
        if (wallAxisGapMm == int.MaxValue)
        {
            return 0;
        }

        if (isoperimetricAreaM2 > RoomOffsetLargeAreaM2 && wallAxisGapMm > RoomOffsetLargeAxisGapMm)
        {
            return RoomOffsetLargeAxisGapCorrectionMm;
        }

        if (isoperimetricAreaM2 > RoomOffsetMediumAreaM2 && wallAxisGapMm > RoomOffsetMediumAxisGapMm)
        {
            return RoomOffsetMediumAxisGapCorrectionMm;
        }

        if (isoperimetricAreaM2 > RoomOffsetSmallAreaM2 && wallAxisGapMm > RoomOffsetSmallAxisGapMm)
        {
            return RoomOffsetSmallAxisGapCorrectionMm;
        }

        return 0;
    }

    // Ровно порог берётся. Стена в пределе важнее Grid.
    public static double ReachMinWidthMm { get; set; } = 50.0;
    // Grid не дальше порога: ближняя пересекающая — только Id, иначе конец на оси впереди.
    public static double ReachMaxMm { get; set; } = 3000.0;
    // Дальше стена не берётся: луч контура и дотягивание конца. За ось — ReachPastWallMm.
    public static double ReachToWallMaxMm { get; set; } = 1500.0;
    // Нет стены в пределе — конец не удлиняется.
    public static double ReachPastWallMm { get; set; } = 150.0;

    // |Δperp| по весу. Разный вес — среднее; одно помещение — плюс добавка; друг на друга — порог вдвое.
    public static double InsulationMergePerpMm { get; set; } = 1000.0;
    public static double RoomHoleMergePerpMm { get; set; } = 1500.0;
    public static double BrickworkMergePerpMm { get; set; } = 2000.0;
    public static double AuxiliaryMergePerpMm { get; set; } = 3000.0;
    public static double SameRoomMergePerpExtraMm { get; set; } = 500.0;
    // Встречные нормали на 11 (сдвиг от стены — по минимуму, без порога): нормаль вверх (+Y) / влево (−X), если средняя глубина до стен там больше порога;
    // иначе — сторона с большей средней глубиной от средней оси (RoomMergePair.OpposeSide).
    public static double MergePreferredNormalMinDepthMm { get; set; } = 1500.0;
    // 11: сдвинутая линия пары не ближе порога к оси параллельной стены, перекрывающей прежний отрезок.
    // Граница — ближайший прежний зазор пары с той же стороны > 0 (и на месте), но не больше порога.
    // Сторона, длина и «своя» не важны.
    public static double MergeWallAxisMinMm { get; set; } = 500.0;
    // 11: пол нового отступа до оси параллельной стены, перекрывающей вдоль хоть одну линию пары.
    // Ближе — сначала пробуем ось линии, затем сдвиг до порога (см. RoomMergePair.ShiftFromWall и Docs/AutoDimension-Rooms.md). Не вышло — отказ near-wall.
    // Прежний меньший положительный зазор с той же стороны можно сохранить или увеличить.
    // Коллинеарные в пределах RoomMergePair.CollinearSameLineMm (50 мм) пол не проверяют: ось не сдвигается.
    public static double MergeWallAxisHardMinMm { get; set; } = 300.0;
    // 11: перекрытие стенами строго между исходными осями больше порога — штраф пары WallBetween = −1; стен строго между осями нет вообще — бонус WallBetween = +1.
    // Целые мм, от каждой линии отдельно; ровно порог и меньше — WallBetween = 0.
    public static double WallBetweenMaxMm { get; set; } = 1000.0;

    public static double MaxMergePerpMm => Math.Max(
        Math.Max(InsulationMergePerpMm, RoomHoleMergePerpMm),
        Math.Max(BrickworkMergePerpMm, AuxiliaryMergePerpMm)) + SameRoomMergePerpExtraMm;

    // Проход пар 10: |разность сумм DimLineScore| меньше порога — сравниваем длину, затем TraceId.
    public static double DimLineScoreTieShare { get; set; } = 0.05;
    public static double PairWallBufferMinMm { get; set; } = 250;

    public static double PairWallBufferMaxMm { get; set; } = 750;

    public static double PairOwnWallBestGapMm { get; set; } = 300;

    public static double PairOwnWallPenaltyGapMm { get; set; } = 3000;

    // 11: минимумы проверяются без ReachShare (сумма до 18); при выборе охват добавляет до 1 балла.
    public static double MergeMinScore { get; set; } = 8.5;

    // 11: счёт линии склейки (до 5) отдельно проходит минимум, высокий счёт пары его не компенсирует.
    public static double MergeLineMinScore { get; set; } = 2.5;

    // 11: восемь коэффициентов исходной пары, отдельно от результата склейки.
    public static double MergePairMinScore { get; set; } = 3.5;

    // 11: три коэффициента результата, отдельно от линии и исходной пары.
    public static double MergeResultMinScore { get; set; } = 1.5;

    // Критический шаг плотности S: ряд размеров подряд со средней длиной короче n · S — плотный (правило — DimensionReferenceDensity).
    // Склейки 10 плотность не режет: критическая линия (тесных > 0) только получает коэффициент плотности DimLineScore 0, иначе 1.
    public static double CriticalDensityStepMm { get; set; } = 50.0;
    // Проход пар в помещении: ≤ порога — победитель, ось на проигравшем и снятие параллельных Id; ровно порог берётся.
    public static double SmallRoomWinnerMaxAreaM2 { get; set; } = 3.0;

    // Тот же проход пар и склейка торцами до этого порога; параллельные Id остаются (полоса после SmallRoomWinnerMaxAreaM2).
    public static double SmallRoomWinnerKeepIdsMaxAreaM2 { get; set; } = 7.0;

    // 10: |Δperp| пары и склейки торцами. Нормали в одну сторону — порог целиком, встречные — половина.
    public static double SmallRoomCollinearPerpMm { get; set; } = 3000.0;

    // Вынос каждого конца перед NewDimension. Merge, отсев линий по весу и Id не меняет.
    public static double DimensionLineOverhangMm { get; set; } = 150.0;

    // План размещения (флаг PlanningEnabled): оси p0 + k·шаг ряда, k = 0…PlanAxisRows; группы крупнее PlanMaxGroup не ищутся.
    public static int PlanAxisRows { get; set; } = 3;

    public static int PlanMaxPasses { get; set; } = 5;

    public static int PlanMaxGroup { get; set; } = 24;

    // Предохранитель: бюджет пробных раскладок на вид (пробу получает каждый ход). Исчерпан — лучший найденный план.
    public static int PlanMaxSimulations { get; set; } = 3000;
    public static double TextLineMinNeighborLengthMm { get; set; } = 3000.0;
    // Близкие параллельные грани: тоньше, при равенстве длиннее. Grid в том же зазоре проигрывает стене.
    // Выемка той же стены: Δalong + порог < max(Thickness). Два торца короче Thickness + порог снимаются оба.
    public static double NearbyParallelFaceMm { get; set; } = 30.0;
    // 07/09/10: новая ось склейки или ось проигравшей пары 09 — не дальше своих параллельных стен обеих линий.
    public static double OwnWallMaxMm { get; set; } = 1500.0;

    // Грань и поперечный сдвиг размерной линии: не дальше оси параллельной стены. Сдвиг комнаты не ограничен.
    public static double ParallelWallAxisMaxMm { get; set; } = 3000.0;

    internal static bool IsBearingWallWidth(double width) =>
        width >= UnitManager.MmToFoot(PerimeterBearingWallMinMm) - WidthEpsilon;
}
