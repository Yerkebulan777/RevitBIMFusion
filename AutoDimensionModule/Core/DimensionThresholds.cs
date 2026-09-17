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
    // (тоньше; при равной толщине — длиннее грань).
    public const double NearbyParallelFaceMm = 25.0;
    // Поперечная дальность грани до размерной линии: 1,5 × PerimeterOffsetMm
    // (периметр и комнаты). Считается по UV-коробке грани, не по геометрическому центру.
    public const double FaceOffsetReachFactor = 1.5;

    internal static bool FaceIsWithinOffsetReach(double perpDistance, double offset) =>
        perpDistance <= (offset * FaceOffsetReachFactor) + 1e-9;

    // ── Room Bounding по толщине стены ──────────────────────────────────────────────

    // Стадия 02: RB on у утеплителя и видимых ≥ порога, остаётся в модели. Off не ставится.
    // Оркестратор коммитит TX (авто-regen). Тот же порог — hole-пары (шаг 7) и min толщина
    // стены-цели дотяга шага 3.
    public const double RoomBoundingWallOnMinWidthMm = 100.0;
    // Fallback веса внешнего контура (2.5a), если «Группа модели» не опознана: ≤ Finish → Finish,
    // ≤ Wall → Wall, иначе / нулевая толщина / витраж → Auxiliary. Room Bounding этот порог не использует.
    public const double FinishWallMaxWidthMm = 50.0;
    public const double WallByWidthMaxMm = 150.0;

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
    public const double BoundaryIdPlanProbeMinSegmentLengthMm = 50.0;
    // В сборе (шаг 2): IFC-кривая с ApproximateLength короче порога не становится сегментом (мелкие
    // ступени контура, мусор). На стадии 02 по видимости ничего не снимается.
    public const double PreMergeMinSegmentLengthMm = 25.0;
    // Шаг 2.5: кривая без ElementId и длиной ≤ порога не становится сегментом и не логируется.
    public const double BoundaryNoIdSkipMaxMm = 50.0;
    // Шаг 2, помещение ≥ SmallRoomAreaM2: пара с линией веса Invisible — Δperp ≤ InvisibleMergePerpMm
    // и along-gap ≤ InvisibleMergeAlongGapFactor от CollinearGapMm; иначе остаток идёт дальше.
    // На шаге 6 Invisible в склейку не входят (линии остаются до стадии 07).
    // Меньше 10 м² — все грани веса Invisible не участвуют в локальном merge. Длина не проверяется.
    // 1 % → 10 мм при CollinearGapMm 1000.
    public const double InvisibleMergeAlongGapFactor = 0.01;
    public const double InvisibleMergePerpMm = 50.0;
    // Разрыв IFC-петли (стык конец→начало соседней кривой, включая последнюю с первой).
    // Угол Г закрывается всегда (дотяг до пересечения). Иначе: больше порога — вставить ребро;
    // меньше — коллинеарные на середину зазора.
    public const double IfcLoopGapMm = 500.0;
    // Max |Δperp| чтобы два соседних ребра IFC считать коллинеарными при зазоре < IfcLoopGapMm.
    public const double IfcLoopCollinearPerpMm = 50.0;

    // ── Единый фильтр после merge (sharedSmall / вложенные встречные / длина-вес) ──

    // Min длина линии по весу — стадия 07, после геометрического фильтра дублей.
    // Invisible — PositiveInfinity в MinLengthMmForWeight, отсекается всегда.
    public const double InsulationMinLengthMm = 50.0;
    public const double WallMinLengthMm = 150.0;
    public const double FinishMinLengthMm = 300.0;
    public const double RoomHoleMinLengthMm = 500.0;
    public const double AuxiliaryMinLengthMm = 5000.0;

    // Площадь, ниже которой помещение считается малым: шаг 2 снимает все грани веса Invisible
    // до merge; шаг 6.2 — sharedSmall.
    public const double SmallRoomAreaM2 = 10.0;
    // Длинные shared-линии не считаются дублями: граница может быть реальной стороной помещения.
    public const double SharedBoundaryKeepLengthMm = 5000.0;
    // Допуск длины общей границы помещений.
    public const double SharedBoundaryLengthToleranceMm = 300.0;
    // Max зазор смещённых параллельных линий со встречными нормалями: одна along-внутри другой
    // (шаг 6.3); из пары остаётся линия с большим Rooms.Count, при равенстве — длиннее,
    // затем с большей суммой площадей Rooms.
    public const double NestedOppositeMaxGapMm = 500.0;
    // Max зазор параллельных линий с подмножеством Id элементов: вложенная линия уступает
    // покрывающей независимо от направления нормалей.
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

    // Порог дотяга конца до оси стены для Insulation/Wall/Finish — доля длины самой линии (L/2).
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
    // Площадь для уменьшения смещения.
    public const double RoomOffsetSmallAreaM2 = 5.0;
    // Площадь для увеличения смещения.
    public const double RoomOffsetMediumAreaM2 = 10.0;
    // Шаг поиска точки внутри помещения.
    public const double RoomInteriorStepMm = 50.0;
    // Смещение тестовой точки от границы помещения.
    public const double RoomPolygonProbeMm = 150.0;


    public static double ResolveRoomOffsetMm(double roomAreaM2, double faceLengthMm, double inwardNormalX, double inwardNormalY)
    {
        bool rightOrBelow = inwardNormalX > 0 || inwardNormalY < 0;
        double baseOffsetMm = rightOrBelow ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;
        double correctionMm = 0;

        if (roomAreaM2 < RoomOffsetSmallAreaM2)
        {
            correctionMm -= RoomOffsetDeltaMm;
        }

        if (roomAreaM2 > RoomOffsetMediumAreaM2)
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
    // InvisibleMergePerpMm — пара с Invisible на шаге 2.
    public static double ResolveMergePerpGapMm(double averageLengthMm)
    {
        return averageLengthMm <= MergePerpGapShortLengthMm
            ? FinishBoundaryMergeMm
            : averageLengthMm <= MergePerpGapLongLengthMm ? MergePerpGapMediumMm : MergePerpGapCeilingMm;
    }
}
