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
    // Направление контура — по стене ≥ порога; тоньше (обшивка) направление не задаёт.
    public static double PerimeterContourGuideMinWidthMm { get; set; } = 100.0;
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

    // Стены в целях отверстия и зазора WallGapMm: толщина не меньше порога.
    // Порог дотяга конца — отдельные константы по весу линии.
    public static double WallReachMinWidthMm { get; set; } = 100.0;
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
    public static double MergePerpGapShortLengthMm { get; set; } = 3000.0;
    public static double MergePerpGapLongLengthMm { get; set; } = 5000.0;
    public static double MergePerpGapMediumMm { get; set; } = 500.0;
    public static double MergePerpGapCeilingMm { get; set; } = 1000.0;
    // Сторона квадратного пробника ElementId в плане. Центр = середина IFC-сегмента,
    // Z = секущая Cut Plane. Хосты — Walls / Columns активного вида.
    public static double BoundaryIdPlanProbeSizeMm { get; set; } = 150.0;
    // После локальной склейки: линия короче или равная порогу снимается.
    // Влившийся в длинную линию кусок остаётся. Без ElementId → Invisible.
    public static double PreMergeMinSegmentLengthMm { get; set; } = 100.0;
    // Разрыв IFC-петли (стык конец→начало соседней кривой, включая последнюю с первой).
    // Угол Г закрывается всегда (дотяг до пересечения). Иначе: больше порога — вставить ребро;
    // меньше — коллинеарные на середину зазора.
    public static double IfcLoopGapMm { get; set; } = 500.0;
    // Max |Δperp| чтобы два соседних ребра IFC считать коллинеарными при зазоре < IfcLoopGapMm.
    public static double IfcLoopCollinearPerpMm { get; set; } = 50.0;

    // ── Фильтр: Weight → Nested → Holes → Shared → Extra ──

    // Holes, Shared, Extra: |среднее нормированных разниц| DimLineScore меньше доли — ничья, остаются обе.
    public static double DimLineScoreTieShare { get; set; } = 0.02;

    // Min длина линии по весу — сразу после склейки 07, снимок 08 Weight, до Nested.
    // Insulation не в таблице (порог 0). Invisible — PositiveInfinity, отсекается всегда.
    public static double RoomHoleMinLengthMm { get; set; } = 300.0;
    public static double BrickworkMinLengthMm { get; set; } = 500.0;
    public static double AuxiliaryMinLengthMm { get; set; } = 3500.0;
    public static double DiagonalMinLengthMm { get; set; } = 500.0;

    // Extra: малая комната по IsoperimetricAreaFtSq доминанты. Габарит (самая длинная
    // линия комнаты) остаётся внутри; проёмы уходят на встречную сторону.
    public static double SmallRoomAreaM2 { get; set; } = 10.0;
    // Shared: длиннее порога не дубль (реальная сторона большого помещения).
    public static double SharedBoundaryKeepLengthMm { get; set; } = 5000.0;
    // Shared и дубль Main на Large: допуск совпадения длин.
    // Nested: продольный допуск выступания вложенной линии за пределы покрывающей.
    public static double FilterLengthToleranceMm { get; set; } = 300.0;
    // Holes: max |Δperp| пары без общей комнаты.
    // Nested: max поперечный зазор той же стороны.
    public static double FilterPairMaxPerpMm { get; set; } = 1500.0;
    // Extra: Extra внутри встречной покрывающей.
    public static double NestedSameElementsMaxGapMm { get; set; } = 3000.0;

    // Множитель CollinearGapMm для пар merge с участием RoomHole.
    public static double HoleCollinearMergeGap { get; set; } = 3000;
    // ── Дотяг концов 10 Extend: ближайшая стена поперёк, толщина строго больше порога ──

    // Конец встаёт на ось стены, в том числе когда он уже на её грани.
    public static double InsulationReachMinWidthMm { get; set; } = 25.0;
    public static double BrickworkReachMinWidthMm { get; set; } = 50.0;
    public static double AuxiliaryReachMinWidthMm { get; set; } = 100.0;
    // RoomHole: стена толще порога. Ось Grid в пределах приоритета побеждает даже ближнюю стену;
    // дальше приоритета ось берётся, только если она ближе стены.
    public static double RoomHoleReachMinWidthMm { get; set; } = 150.0;
    public static double RoomHoleGridPriorityMm { get; set; } = 3000.0;
    // Нет ни стены, ни оси Grid в пределах приоритета — конец удлиняется на эту величину.
    public static double ExtendOpenEndMm { get; set; } = 150.0;
    // Insulation / Brickwork / Auxiliary: конец не уходит дальше половины длины самой линии.
    public static double WallReachLengthFactor { get; set; } = 0.5;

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
    // Изопериметрическая площадь для поправки +100 мм.
    public static double RoomOffsetLargeAreaM2 { get; set; } = 15.0;
    // Поправка offset для площади больше 15 м².
    public static double RoomOffsetLargeCorrectionMm { get; set; } = 100.0;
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
        else if (isoperimetricAreaM2 > RoomOffsetLargeAreaM2)
        {
            correctionMm += RoomOffsetLargeCorrectionMm;
        }
        else if (isoperimetricAreaM2 > RoomOffsetMediumAreaM2)
        {
            correctionMm += RoomOffsetDeltaMm;
        }

        return baseOffsetMm + correctionMm;
    }

    // Δperp-порог пары merge по средней длине двух линий: ступени 300 / 500 / 1000 мм.
    public static double ResolveMergePerpGapMm(double averageLengthMm)
    {
        return averageLengthMm <= MergePerpGapShortLengthMm
            ? FinishBoundaryMergeMm
            : averageLengthMm <= MergePerpGapLongLengthMm ? MergePerpGapMediumMm : MergePerpGapCeilingMm;
    }

    // Nested: проверка покрытия отрезка [innerMin, innerMax] отрезком [coverMin, coverMax]
    // вдоль оси с допуском выступания торцов ≤ FilterLengthToleranceMm (300 мм).
    // Покрывающая линия должна быть не короче вложенной, и отрезки должны фактически перекрываться.
    public static bool IsInsideCoverAlongMm(double coverMinMm, double coverMaxMm, double innerMinMm, double innerMaxMm) =>
        coverMaxMm - coverMinMm >= innerMaxMm - innerMinMm
        && coverMinMm - innerMinMm <= FilterLengthToleranceMm
        && innerMaxMm - coverMaxMm <= FilterLengthToleranceMm
        && coverMaxMm - innerMinMm > 0
        && innerMaxMm - coverMinMm > 0;
}
