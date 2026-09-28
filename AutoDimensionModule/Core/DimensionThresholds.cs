namespace AutoDimensionModule.Core;

// Значения по умолчанию. Окно AUTODIM → Settings переопределяет их из
// Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml в начале каждого прогона (DimensionAlgorithmSettings).
internal static class DimensionThresholds
{
    // ── Наружный периметр (flood-fill) ──────────────────────────────────────────────

    // Запас сетки за пределами периметра.
    public static double PerimeterGridMarginMm { get; set; } = 1000.0;
    // Размер ячейки flood-fill сетки.
    public static double PerimeterGridCellMm { get; set; } = 100.0;
    // Минимальная длина фасадного участка.
    public static double PerimeterMinFacadeLengthMm { get; set; } = 300.0;
    // Слоёв пакета фасада (обшивка/утеплитель + конструкция), включая наружную кожу flood.
    public static int PerimeterFacadeMaxWythes { get; set; } = 5;

    // ── Размеры периметра / debug-контур ───────────────────────────────────────────

    // Смещение размерной линии от периметра.
    public static double PerimeterOffsetMm { get; set; } = 1000.0;
    // Контур — наружная грань самой крайней наружу стены ≥ порога; тоньше (обшивка) грань не задаёт.
    // Тот же порог — несущая для выравнивания обшивки и слияния осей. Утеплитель 50 мм — уже стена.
    public static double PerimeterContourGuideMinWidthMm { get; set; } = 25.0;
    // Крайняя стена задаёт грань, если не короче порога; иначе — самая длинная из подходящих.
    public static double PerimeterContourGuideMinLengthMm { get; set; } = 1000.0;
    // Допуск поперечного смещения коллинеарных участков.
    public static double ContourCollinearPerpMm { get; set; } = 500.0;
    // Допустимый зазор вдоль оси при merge коллинеарных (along-gap) — периметр и комнаты.
    public static double CollinearGapMm { get; set; } = 1000.0;
    // Максимальное удлинение луча контура.
    public static double ContourRayMaxExtensionMm { get; set; } = 1500.0;
    // Максимальное удлинение фасадного участка.
    public static double ContourFacadeExtendMaxMm { get; set; } = 5000.0;
    // Минимальный синус поворота контура.
    public static double ContourMinTurnSin { get; set; } = 0.5;
    // Допуск параллельности участков контура периметра (не room-конвейер).
    public static double ContourParallelToleranceDeg { get; set; } = 3.0;
    // Максимальный угол короткого параллельного участка.
    public static double ContourParallelStubMaxDeg { get; set; } = 10.0;
    // Минимальное отношение сторон для оси колонны.
    public static double ColumnAxisMinAspectRatio { get; set; } = 2.0;

    // ── Вынос размерной линии ─────────────────────────────────────────────────────

    // Каждый конец размерной линии удлиняется на порог перед NewDimension
    // (периметр и комнаты). Геометрия merge/cull/Id не меняется.
    public static double DimensionLineOverhangMm { get; set; } = 150.0;
    // Временный Outline вокруг размерной линии (периметр и помещения): 150 мм во все стороны.
    // Id: колонна по Outline.Intersects; стена ещё параллельна или перпендикулярна линии.
    public static double DimensionIdOutlineMm { get; set; } = 150.0;
    // Параллельные грани стен с нормалью вдоль размерной линии ближе порога: одна по приоритету
    // (тоньше; при равной толщине — длиннее грань). Та же стена — ещё выемка
    // Δalong + NearbyParallelFaceMm < max(Thickness) (тот же порог — запас к неточному Width);
    // два торца одной стены (длина в плане ≤ Thickness + порог) снимаются оба.
    public static double NearbyParallelFaceMm { get; set; } = 25.0;
    // Поперечная дальность грани до размерной линии: 1,5 × PerimeterOffsetMm
    // (периметр и комнаты). Считается по UV-коробке грани, не по геометрическому центру.
    public static double FaceOffsetReachFactor { get; set; } = 1.5;

    internal static bool FaceIsWithinOffsetReach(double perpDistance, double offset) =>
        perpDistance <= (offset * FaceOffsetReachFactor) + 1e-9;

    // ── Толщина стены для целей дотяга ───────────────────────────────────────────────

    // Стены в целях отверстия и зазора WallGapMm: толщина строго больше порога.
    // Порог дотяга конца — отдельные константы по весу линии.
    public static double WallReachMinWidthMm { get; set; } = 15.0;
    // Шаг проб WallGapMm вдоль оси. Правило стыков — AxisGapMm.
    public static double WallGapSampleStepMm { get; set; } = 1500.0;
    // Fallback веса внешнего контура, если «Группа модели» не опознана: ≤ порог → Insulation,
    // ≤ Brickwork → Brickwork, иначе / нулевая толщина / витраж → Auxiliary.
    public static double InsulationByWidthMaxMm { get; set; } = 50.0;
    public static double BrickworkByWidthMaxMm { get; set; } = 150.0;

    // ── Finish-контур помещений + merge внутри комнаты ───────────────────────────────

    // Допуск поперечного сближения границ при merge (Δperp) — ступень L ≤ 3 м и плоский
    // Δperp дотяга коллинеарных разрывов. Дальше — ступени ResolveMergePerpGapMm.
    public static double FinishBoundaryMergeMm { get; set; } = 300.0;

    // Ступени Δperp merge по средней длине двух линий пары.
    // L ≤ 3 м → 300; 3 м < L ≤ 5 м → 500; L > 5 м → 1000 (потолок).
    // CrossMerge: общее помещение и одинаковый вес — ступень × SharedRoomSameWeightPerpFactor.
    public static double MergePerpGapShortLengthMm { get; set; } = 3000.0;
    public static double MergePerpGapLongLengthMm { get; set; } = 5000.0;
    public static double MergePerpGapMediumMm { get; set; } = 500.0;
    public static double MergePerpGapCeilingMm { get; set; } = 1000.0;
    // Только CrossMerge. Локальный merge множитель не применяет.
    public const double SharedRoomSameWeightPerpFactor = 3.0;
    // Концы соседних сегментов ближе порога — один угол: общая точка переживает round-trip.
    // Периметр (PerimeterEdgeOuterFace) и стыки Id помещений (DimensionLineIds).
    public const double CornerJoinMm = 1.0;
    // Сторона квадратного пробника ElementId в плане. Центр = середина части хорды,
    // Z = секущая Cut Plane. Хосты — Walls / Columns активного вида.
    public static double BoundaryIdPlanProbeSizeMm { get; set; } = 150.0;
    // Длинная хорда IFC делится на равные части около этой длины. Квадрат — в середине каждой.
    // При 1000 мм грань длиннее 1500 мм — уже две части.
    public static double FinishProbeStepMm { get; set; } = 1000.0;

    // До шага — одна часть. С полутора шагов — две, дальше длина части ближе всего к шагу.
    internal static int FinishProbePieceCount(double lengthMm, double stepMm)
    {
        if (stepMm <= 0 || lengthMm <= stepMm)
        {
            return 1;
        }

        return (int)Math.Round(lengthMm / stepMm, MidpointRounding.AwayFromZero);
    }
    // После локальной склейки: линия короче или равная порогу снимается.
    // Влившийся в длинную линию кусок остаётся. Без ElementId → Invisible.
    public static double PreMergeMinSegmentLengthMm { get; set; } = 100.0;
    // Разрыв IFC-петли (стык конец→начало соседней кривой, включая последнюю с первой).
    // Угол Г закрывается всегда (дотяг до пересечения). Иначе: больше порога — вставить ребро;
    // меньше — коллинеарные на середину зазора.
    public static double IfcLoopGapMm { get; set; } = 500.0;
    // Max |Δperp| чтобы два соседних ребра IFC считать коллинеарными при зазоре < IfcLoopGapMm.
    public static double IfcLoopCollinearPerpMm { get; set; } = 50.0;

    // ── Фильтр: Extend → Weight → Opposite → Cross (склейка и вложенная) ──

    // Opposite: |среднее| DimLineScore меньше доли — ничья, остаются обе.
    public static double DimLineScoreTieShare { get; set; } = 0.02;

    // Min длина линии по весу — снимок 08 Weight, сразу после дотяга 07 и до встречных.
    // Insulation не в таблице (порог 0). Invisible — PositiveInfinity, отсекается всегда.
    public static double RoomHoleMinLengthMm { get; set; } = 300.0;
    public static double BrickworkMinLengthMm { get; set; } = 500.0;
    public static double AuxiliaryMinLengthMm { get; set; } = 3500.0;
    public static double DiagonalMinLengthMm { get; set; } = 500.0;

    // Cross: продольный допуск выступания вложенной линии за пределы покрывающей.
    // Opposite: выступ короткой линии внутри встречной покрывающей.
    public static double FilterLengthToleranceMm { get; set; } = 300.0;
    // Opposite: max |Δperp| пары отверстий без общей комнаты.
    // Cross: max поперечный зазор вложенной той же стороны.
    public static double FilterPairMaxPerpMm { get; set; } = 1500.0;
    // Opposite: зазор поперёк оси у любой встречной пары (общая стена и покрывающая).
    public static double OppositePairMaxPerpMm { get; set; } = 1500.0;
    // Opposite: встречные, которые продолжают прямую. Ближе порога поперёк — общая ось посередине.
    public static double OppositeCollinearPerpMm { get; set; } = 150.0;

    // Множитель CollinearGapMm для пар merge с участием RoomHole.
    public static double HoleCollinearMergeGap { get; set; } = 3000;
    // ── Дотяг концов 07 Extend: ближайшая стена поперёк, толщина строго больше порога ──

    public static double InsulationReachMinWidthMm { get; set; } = 25.0;
    public static double BrickworkReachMinWidthMm { get; set; } = 50.0;
    public static double AuxiliaryReachMinWidthMm { get; set; } = 100.0;
    // RoomHole: стена толще порога. Ось Grid в пределах доли длины побеждает даже ближнюю стену.
    public static double RoomHoleReachMinWidthMm { get; set; } = 150.0;
    // Максимум до стены и до оси Grid — доля длины линии. Дальше — ExtendOpenEndMm.
    public static double InsulationReachLengthFactor { get; set; } = 0.5;
    public static double RoomHoleReachLengthFactor { get; set; } = 3.0;
    public static double BrickworkReachLengthFactor { get; set; } = 0.5;
    public static double AuxiliaryReachLengthFactor { get; set; } = 0.5;
    // Стена в пределе — конец проходит ось ещё на эту величину. Проём остаётся на оси.
    public static double InsulationReachPastCenterMm { get; set; } = 50.0;
    public static double BrickworkReachPastCenterMm { get; set; } = 100.0;
    public static double AuxiliaryReachPastCenterMm { get; set; } = 0.0;
    // Нет цели в пределе — конец на эту величину. Ось Grid в пределе — ещё эта величина за осью.
    public static double ExtendOpenEndMm { get; set; } = 100.0;

    // ── Offset внутрь помещения ────────────────────────────────────────────────────

    // Базовое смещение для правой или нижней грани.
    public static double RoomOffsetBaseRightOrBelowMm { get; set; } = 500.0;
    // Базовое смещение для левой или верхней грани.
    public static double RoomOffsetBaseLeftOrAboveMm { get; set; } = 250.0;
    // Поправка −50 / +50 мм по изопериметрической площади.
    public static double RoomOffsetDeltaMm { get; set; } = 50.0;
    // Изопериметрическая площадь для уменьшения смещения.
    public static double RoomOffsetSmallAreaM2 { get; set; } = 5.0;
    // Изопериметрическая площадь для поправки +50 мм.
    public static double RoomOffsetMediumAreaM2 { get; set; } = 10.0;
    public static double RoomOffsetWideGapMm { get; set; } = 3000.0;
    public static double RoomOffsetWideGapCorrectionMm { get; set; } = 50.0;
    public static double RoomOffsetFarGapMm { get; set; } = 5000.0;
    public static double RoomOffsetFarGapCorrectionMm { get; set; } = 100.0;
    // Шаг поиска точки внутри помещения.
    public static double RoomInteriorStepMm { get; set; } = 50.0;
    // Смещение тестовой точки от границы помещения.
    public static double RoomPolygonProbeMm { get; set; } = 150.0;


    public static double ResolveRoomOffsetMm(double isoperimetricAreaM2, double inwardNormalX, double inwardNormalY)
    {
        bool rightOrBelow = inwardNormalX > 0 || inwardNormalY < 0;
        double baseOffsetMm = rightOrBelow ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;
        double correctionMm = 0;

        if (isoperimetricAreaM2 < RoomOffsetSmallAreaM2)
        {
            correctionMm -= RoomOffsetDeltaMm;
        }
        else if (isoperimetricAreaM2 > RoomOffsetMediumAreaM2)
        {
            correctionMm += RoomOffsetDeltaMm;
        }

        return baseOffsetMm + correctionMm;
    }

    // Одна ступень по зазору до сдвига. int.MaxValue — стены нет, не расстояние.
    public static double ResolveRoomOffsetGapCorrectionMm(int wallGapMm)
    {
        if (wallGapMm == int.MaxValue)
        {
            return 0;
        }

        if (wallGapMm > RoomOffsetFarGapMm)
        {
            return RoomOffsetFarGapCorrectionMm;
        }

        if (wallGapMm > RoomOffsetWideGapMm)
        {
            return RoomOffsetWideGapCorrectionMm;
        }

        return 0;
    }

    // Δperp-порог пары merge по средней длине двух линий: ступени 300 / 500 / 1000 мм.
    // sharedRoomSameWeight — только общий мерж: ступень ×3.
    public static double ResolveMergePerpGapMm(double averageLengthMm, bool sharedRoomSameWeight = false)
    {
        double gapMm = averageLengthMm <= MergePerpGapShortLengthMm
            ? FinishBoundaryMergeMm
            : averageLengthMm <= MergePerpGapLongLengthMm ? MergePerpGapMediumMm : MergePerpGapCeilingMm;
        return sharedRoomSameWeight ? gapMm * SharedRoomSameWeightPerpFactor : gapMm;
    }

    // Cross: проверка покрытия отрезка [innerMin, innerMax] отрезком [coverMin, coverMax]
    // вдоль оси с допуском выступания торцов ≤ FilterLengthToleranceMm (300 мм).
    // Покрывающая линия должна быть не короче вложенной, и отрезки должны фактически перекрываться.
    public static bool IsInsideCoverAlongMm(double coverMinMm, double coverMaxMm, double innerMinMm, double innerMaxMm) =>
        coverMaxMm - coverMinMm >= innerMaxMm - innerMinMm
        && coverMinMm - innerMinMm <= FilterLengthToleranceMm
        && innerMaxMm - coverMaxMm <= FilterLengthToleranceMm
        && coverMaxMm - innerMinMm > 0
        && innerMaxMm - coverMinMm > 0;
}
