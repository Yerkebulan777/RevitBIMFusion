namespace AutoDimensionModule.Core;

internal static class DimensionThresholds
{
    // ── Наружный периметр (flood-fill) ──────────────────────────────────────────────

    // Запас сетки за пределами периметра.
    public const double PerimeterGridMarginMm = 1000.0;
    // Размер ячейки flood-fill сетки.
    public const double PerimeterGridCellMm = 100.0;
    // Минимальная длина фасадного участка.
    public const double PerimeterMinFacadeLengthMm = 300.0;
    // Слоёв пакета фасада (обшивка/утеплитель + конструкция), включая наружную кожу flood.
    public const int PerimeterFacadeMaxWythes = 5;

    // ── Размеры периметра / debug-контур ───────────────────────────────────────────

    // Смещение размерной линии от периметра.
    public const double PerimeterOffsetMm = 1000.0;
    // Направление контура — по стене ≥ порога; тоньше (обшивка) направление не задаёт.
    public const double PerimeterContourGuideMinWidthMm = 100.0;
    // Допуск поперечного смещения коллинеарных участков.
    public const double ContourCollinearPerpMm = 500.0;
    // Допустимый зазор вдоль оси при merge коллинеарных (along-gap) — периметр и комнаты.
    public const double CollinearGapMm = 1000.0;
    // Максимальное удлинение луча контура.
    public const double ContourRayMaxExtensionMm = 1500.0;
    // Максимальное удлинение фасадного участка.
    public const double ContourFacadeExtendMaxMm = 5000.0;
    // Минимальный синус поворота контура.
    public const double ContourMinTurnSin = 0.5;
    // Допуск параллельности участков контура периметра (не room-конвейер).
    public const double ContourParallelToleranceDeg = 3.0;
    // Максимальный угол короткого параллельного участка.
    public const double ContourParallelStubMaxDeg = 10.0;
    // Минимальное отношение сторон для оси колонны.
    public const double ColumnAxisMinAspectRatio = 2.0;

    // ── Вынос размерной линии ─────────────────────────────────────────────────────

    // Каждый конец размерной линии удлиняется на порог перед NewDimension
    // (периметр и комнаты). Геометрия merge/cull/Id не меняется.
    public const double DimensionLineOverhangMm = 150.0;
    // Временный Outline вокруг размерной линии (периметр и помещения): 150 мм во все стороны.
    // Id: колонна по Outline.Intersects; стена ещё параллельна или перпендикулярна линии.
    public const double DimensionIdOutlineMm = 150.0;
    // Параллельные грани стен с нормалью вдоль размерной линии ближе порога: одна по приоритету
    // (тоньше; при равной толщине — длиннее грань). Та же стена — ещё выемка
    // Δalong + NearbyParallelFaceMm < max(Thickness) (тот же порог — запас к неточному Width);
    // два торца одной стены (длина в плане ≤ Thickness + порог) снимаются оба.
    public const double NearbyParallelFaceMm = 25.0;
    // Поперечная дальность грани до размерной линии: 1,5 × PerimeterOffsetMm
    // (периметр и комнаты). Считается по UV-коробке грани, не по геометрическому центру.
    public const double FaceOffsetReachFactor = 1.5;

    internal static bool FaceIsWithinOffsetReach(double perpDistance, double offset) =>
        perpDistance <= (offset * FaceOffsetReachFactor) + 1e-9;

    // ── Толщина стены для целей дотяга ───────────────────────────────────────────────

    // Min толщина стены-цели дотяга шага 3 и hole-пар (шаг 7).
    public const double WallReachMinWidthMm = 100.0;
    // Fallback веса внешнего контура (2.5a), если «Группа модели» не опознана: ≤ порог → Insulation,
    // ≤ Brickwork → Brickwork, иначе / нулевая толщина / витраж → Auxiliary.
    public const double InsulationByWidthMaxMm = 50.0;
    public const double BrickworkByWidthMaxMm = 150.0;

    // ── Finish-контур помещений + merge внутри комнаты ───────────────────────────────

    // Допуск поперечного сближения границ при merge (Δperp) — ступень L ≤ 3 м и плоский
    // Δperp дотяга коллинеарных разрывов (02). Дальше — ступени ResolveMergePerpGapMm.
    public const double FinishBoundaryMergeMm = 300.0;

    // Ступени Δperp merge (шаги 3 и 6) по средней длине двух линий пары.
    // L ≤ 3 м → 300; 3 м < L ≤ 5 м → 500; L > 5 м → 1000 (потолок).
    public const double MergePerpGapShortLengthMm = 3000.0;
    public const double MergePerpGapLongLengthMm = 5000.0;
    public const double MergePerpGapMediumMm = 500.0;
    public const double MergePerpGapCeilingMm = 1000.0;
    // Шаг 2.5: сторона квадратного пробника ElementId в плане. Центр = середина IFC-сегмента,
    // Z = секущая Cut Plane. Хосты — Walls / Columns активного вида.
    public const double BoundaryIdPlanProbeSizeMm = 150.0;
    // Сбор (шаг 2): IFC-кривая и тесселированная хорда ≤ порога не становятся сегментом.
    // Без ElementId длиннее порога → Invisible (отсев на стадии 07). На шаге 2 по видимости не снимаем.
    public const double PreMergeMinSegmentLengthMm = 100.0;
    // Разрыв IFC-петли (стык конец→начало соседней кривой, включая последнюю с первой).
    // Угол Г закрывается всегда (дотяг до пересечения). Иначе: больше порога — вставить ребро;
    // меньше — коллинеарные на середину зазора.
    public const double IfcLoopGapMm = 500.0;
    // Max |Δperp| чтобы два соседних ребра IFC считать коллинеарными при зазоре < IfcLoopGapMm.
    public const double IfcLoopCollinearPerpMm = 50.0;

    // ── Стадия 07 / шаг 5: 5.2 Shared → 5.3 Nested → 5.4 Extra малой → 5.5 длина-вес ──

    // 5.5 Min длина линии по весу — после 5.2–5.4.
    // Insulation не в таблице (порог 0). Invisible — PositiveInfinity, отсекается всегда.
    public const double RoomHoleMinLengthMm = 300.0;
    public const double BrickworkMinLengthMm = 500.0;
    public const double AuxiliaryMinLengthMm = 3500.0;

    // 5.4 Extra: малая комната по IsoperimetricAreaFtSq доминанты. Габарит (самая длинная
    // линия комнаты) остаётся внутри; проёмы уходят на встречную сторону.
    public const double SmallRoomAreaM2 = 10.0;
    // 5.2 Shared: длиннее порога не дубль (реальная сторона большого помещения).
    public const double SharedBoundaryKeepLengthMm = 5000.0;
    // 5.2 Shared и 5.4 дубль Main на Large: допуск совпадения длин.
    public const double SharedBoundaryLengthToleranceMm = 300.0;
    // 5.3 Nested: поперечный зазор той же стороны. 1500 и больше не склеиваются.
    public const double NestedCoverMaxGapMm = 1500.0;
    // 5.3 Nested: продольный допуск выступания вложенной линии за пределы покрывающей (300 мм).
    public const double NestedCoverAlongToleranceMm = 300.0;
    // 5.4 Extra: Extra внутри встречной покрывающей.
    public const double NestedSameElementsMaxGapMm = 3000.0;

    // Множитель CollinearGapMm для пар merge с участием RoomHole (шаг 2).
    public const double HoleCollinearMergeGap = 3000;
    // Max |Δperp| для hole-пары без общей комнаты (шаг 7).
    public const double RoomHolePairMaxPerpMm = 1500.0;
    // Шаги 7/3, дотяг конца RoomHole: Grid в пределах порога — цель, даже если стена ближе;
    // дальше порога — ближайшая из Grid и стены ≥ 100 мм (стена дальше Grid → Grid). Порога
    // дальности нет: шахта/колонна привязывается к ближайшей перпендикулярной цели.
    public const double RoomHoleGridPriorityMm = 3000.0;

    // ── Дотягивание концов до стены (шаг 3) ────────────────────────────────────────

    // Порог дотяга конца до оси стены для Insulation/Brickwork — доля длины самой линии (L/2).
    // RoomHole — без порога, цель выбирает RoomHoleGridReach (Grid первична, стена — fallback).
    // Auxiliary и Invisible на шаге 3 не дотягиваются.
    public const double WallReachLengthFactor = 0.5;

    // ── Offset внутрь помещения ────────────────────────────────────────────────────

    // Базовое смещение для правой или нижней грани.
    public const double RoomOffsetBaseRightOrBelowMm = 500.0;
    // Базовое смещение для левой или верхней грани.
    public const double RoomOffsetBaseLeftOrAboveMm = 250.0;
    // Шаг поправки смещения помещения.
    public const double RoomOffsetDeltaMm = 50.0;
    // Длина грани для увеличения смещения.
    public const double RoomOffsetLongLineLengthMm = 3000.0;
    // Длина грани для уменьшения смещения.
    public const double RoomOffsetShortLineLengthMm = 1000.0;
    // Изопериметрическая площадь для уменьшения смещения.
    public const double RoomOffsetSmallAreaM2 = 5.0;
    // Изопериметрическая площадь для увеличения смещения.
    public const double RoomOffsetMediumAreaM2 = 10.0;
    // Шаг поиска точки внутри помещения.
    public const double RoomInteriorStepMm = 50.0;
    // Смещение тестовой точки от границы помещения.
    public const double RoomPolygonProbeMm = 150.0;


    public static double ResolveRoomOffsetMm(double isoperimetricAreaM2, double faceLengthMm, double inwardNormalX, double inwardNormalY)
    {
        bool rightOrBelow = inwardNormalX > 0 || inwardNormalY < 0;
        double baseOffsetMm = rightOrBelow ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;
        double correctionMm = 0;

        if (isoperimetricAreaM2 < RoomOffsetSmallAreaM2)
        {
            correctionMm -= RoomOffsetDeltaMm;
        }

        if (isoperimetricAreaM2 > RoomOffsetMediumAreaM2)
        {
            correctionMm += RoomOffsetDeltaMm;
        }

        if (faceLengthMm > RoomOffsetLongLineLengthMm)
        {
            correctionMm += RoomOffsetDeltaMm;
        }

        if (faceLengthMm < RoomOffsetShortLineLengthMm)
        {
            correctionMm -= RoomOffsetDeltaMm;
        }

        double offsetMm = baseOffsetMm + correctionMm;
        return offsetMm;
    }

    // Δperp-порог пары merge (шаги 2 и 6) по средней длине двух линий: ступени 300 / 500 / 1000 мм.
    public static double ResolveMergePerpGapMm(double averageLengthMm)
    {
        return averageLengthMm <= MergePerpGapShortLengthMm
            ? FinishBoundaryMergeMm
            : averageLengthMm <= MergePerpGapLongLengthMm ? MergePerpGapMediumMm : MergePerpGapCeilingMm;
    }

    // 5.3 Nested: проверка покрытия отрезка [innerMin, innerMax] отрезком [coverMin, coverMax]
    // вдоль оси с допуском выступания торцов ≤ NestedCoverAlongToleranceMm (300 мм).
    // Покрывающая линия должна быть не короче вложенной, и отрезки должны фактически перекрываться.
    public static bool IsInsideCoverAlongMm(
        double coverMinMm,
        double coverMaxMm,
        double innerMinMm,
        double innerMaxMm,
        double toleranceMm = NestedCoverAlongToleranceMm) =>
        coverMaxMm - coverMinMm >= innerMaxMm - innerMinMm
        && coverMinMm - innerMinMm <= toleranceMm
        && innerMaxMm - coverMaxMm <= toleranceMm
        && coverMaxMm - innerMinMm > 0
        && innerMaxMm - coverMinMm > 0;
}
