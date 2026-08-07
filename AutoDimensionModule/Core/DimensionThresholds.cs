namespace AutoDimensionModule.Core;

/// <summary>
/// Числовые пороги и отступы (мм, кроме отмеченных). Единственное место правки.
/// </summary>
public static class DimensionThresholds
{
    // ── Наружный периметр (flood-fill) ──────────────────────────────────────────────

    /// <summary>Запас сетки flood-fill за габаритом плана — стартовая зона BFS «снаружи».</summary>
    public const double PerimeterGridMarginMm = 1000.0;

    /// <summary>Размер ячейки flood-fill. Выступы мельче удвоенной ячейки невидимы.</summary>
    public const double PerimeterGridCellMm = 100.0;

    /// <summary>
    /// Минимальная наружная длина стены для попадания в периметр; короче — проверяется целиком.
    /// </summary>
    public const double PerimeterMinFacadeLengthMm = 300.0;

    // ── Размеры периметра / debug-контур ───────────────────────────────────────────

    /// <summary>Отступ чёрной debug-линии периметра наружу от оси (1c).</summary>
    public const double PerimeterOffsetMm = 1000.0;

    /// <summary>Запас конца room-линии, если перпендикулярной стены на пути нет (2c.6).</summary>
    public const double EndpointGapMm = 200.0;

    /// <summary>
    /// Max |Δperp| при слиянии коллинеарных осевых участков
    /// и порог «natural» удлинения угла в <c>WallContourRayCloser</c>.
    /// </summary>
    public const double ContourCollinearPerpMm = 500.0;

    /// <summary>Max зазор вдоль оси при слиянии коллинеарных участков (мост через колонну/разрыв).</summary>
    public const double ContourCollinearGapMm = 1500.0;

    /// <summary>Максимальное продление/обрезка конца сегмента до сопряжения с непараллельным соседом.</summary>
    public const double ContourRayMaxExtensionMm = 1500.0;

    /// <summary>
    /// Продление фасадных осей до пересечения при разрыве у дуги (fallback сопряжения).
    /// </summary>
    public const double ContourFacadeExtendMaxMm = 5000.0;

    /// <summary>Мин. |sin| угла между соседями для сопряжения. 0.5 = sin 30° → поворот [30°, 150°].</summary>
    public const double ContourMinTurnSin = 0.5;

    /// <summary>Max отклонение стороны контура от направления оси стены.</summary>
    public const double ContourParallelToleranceDeg = 3.0;

    /// <summary>Max угол между осями для отсечения короткого параллельного stub.</summary>
    public const double ContourParallelStubMaxDeg = 10.0;

    /// <summary>Min aspect max/min плана колонны для debug-оси: max ≥ min × ratio.</summary>
    public const double ColumnAxisMinAspectRatio = 2.0;

    // ── Room Bounding по толщине стены ──────────────────────────────────────────────

    /// <summary>Порог толщины для <c>hiddenThin</c> (2b').</summary>
    public const double RoomBoundingWallMinWidthMm = 50.0;

    /// <summary>Порог включения Room Bounding: <c>Width</c> ≥.</summary>
    public const double RoomBoundingWallOnMinWidthMm = 100.0;

    // ── Finish-контур помещений + merge ──────────────────────────────────────────────

    /// <summary>
    /// Merge finish-границ внутри комнаты: max Δperp и max gap вдоль оси для коллинеарных линий.
    /// </summary>
    public const double FinishBoundaryMergeMm = 300.0;

    /// <summary>Сопоставление IFC-кривой и <c>BoundarySegment</c> по ElementId.</summary>
    public const double ElementMatchToleranceMm = 300.0;

    // ── Пост-фильтры после merge (short / hiddenThin / sharedSmall) ────────────────────────────────────

    /// <summary>После merge finish-границ: сегменты короче порога отсекаются (кроме утеплителя).</summary>
    public const double MinMergedBoundaryMm = 100.0;

    /// <summary>
    /// Площадь помещения (м²), ниже которой применяется фильтр shared-стен.
    /// Не связано с <see cref="RoomOffsetMediumAreaM2"/> — совпадает случайно, правь раздельно.
    /// </summary>
    public const double SmallRoomAreaM2 = 10.0;

    /// <summary>
    /// Допуск сравнения длин merged-линий одной shared-стены с обеих сторон.
    /// Совпали — сторона малого помещения отбрасывается.
    /// </summary>
    public const double SharedBoundaryLengthToleranceMm = 300.0;

    /// <summary>
    /// Линии по граням-разделителям помещений длиннее порога не учитываются —
    /// длинный разделитель не несёт полезной размерной информации.
    /// </summary>
    public const double RoomSeparationMaxKeepMm = 1000.0;

    // ── Offset внутрь помещения + cross-room merge ──────────────────────────────────────────

    /// <summary>Merge offset-линий: max Δperp (per-room и cross-room); max gap — только per-room.</summary>
    public const double RoomOffsetMergeMm = 300.0;

    /// <summary>
    /// База отступа, когда offset-линия расположена правее (X+) или ниже (Y-) грани помещения.
    /// Главное правило: зависит от положения линии относительно грани
    /// (см. <see cref="ResolveRoomOffsetMm"/>).
    /// </summary>
    public const double RoomOffsetBaseRightOrBelowMm = 450.0;

    /// <summary>База отступа, когда offset-линия расположена левее или выше грани помещения.</summary>
    public const double RoomOffsetBaseLeftOrAboveMm = 150.0;

    /// <summary>Поправка к базе для ступени «малое» (площадь &lt; <see cref="RoomOffsetSmallAreaM2"/>).</summary>
    public const double RoomOffsetSmallMm = -50.0;

    /// <summary>
    /// Поправка к базе для ступени «среднее» (площадь от <see cref="RoomOffsetSmallAreaM2"/>
    /// до <see cref="RoomOffsetMediumAreaM2"/> включительно).
    /// </summary>
    public const double RoomOffsetMediumDeltaMm = 0.0;

    /// <summary>Поправка к базе для ступени «большое» (площадь &gt; <see cref="RoomOffsetMediumAreaM2"/>).</summary>
    public const double RoomOffsetLargeMm = 50.0;

    /// <summary>Поправка для длинных линий (длина &gt; <see cref="RoomOffsetLongLineLengthMm"/>).</summary>
    public const double RoomOffsetLongLineDeltaMm = 50.0;

    /// <summary>Поправка для коротких линий (длина &lt; <see cref="RoomOffsetShortLineLengthMm"/>).</summary>
    public const double RoomOffsetShortLineDeltaMm = -50.0;

    /// <summary>Порог «длинной» линии: длина &gt; порога даёт <see cref="RoomOffsetLongLineDeltaMm"/>.</summary>
    public const double RoomOffsetLongLineLengthMm = 3000.0;

    /// <summary>Порог «короткой» линии: длина &lt; порога даёт <see cref="RoomOffsetShortLineDeltaMm"/>.</summary>
    public const double RoomOffsetShortLineLengthMm = 1000.0;

    /// <summary>Верхняя граница площади (м²) ступени <see cref="RoomOffsetSmallMm"/>, исключительно.</summary>
    public const double RoomOffsetSmallAreaM2 = 5.0;

    /// <summary>
    /// Порог площади (м²) ступени «большое»: площадь &gt; порога (ровно 10 м² остаётся в «среднем»).
    /// Не связано с <see cref="SmallRoomAreaM2"/> — совпадает случайно, правь раздельно.
    /// </summary>
    public const double RoomOffsetMediumAreaM2 = 10.0;

    /// <summary>
    /// База max gap вдоль оси при cross-room merge — перепрыгнуть разрыв между сегментами
    /// (колонна, простенок). Растёт по длине линий: см. <see cref="ResolveCrossMergeGapMm"/>.
    /// </summary>
    public const double RoomCrossMergeGapMm = 500.0;

    /// <summary>Gap для пары, где длиннейшая линия &gt; <see cref="RoomCrossMergeLongLineMm"/>.</summary>
    public const double RoomCrossMergeGapLongMm = 1000.0;

    /// <summary>Gap для пары, где длиннейшая линия &gt; <see cref="RoomCrossMergeVeryLongLineMm"/>. Верхняя граница шкалы.</summary>
    public const double RoomCrossMergeGapVeryLongMm = 1500.0;

    /// <summary>Длина линии, выше которой gap поднимается до <see cref="RoomCrossMergeGapLongMm"/>.</summary>
    public const double RoomCrossMergeLongLineMm = 3000.0;

    /// <summary>Длина линии, выше которой gap поднимается до <see cref="RoomCrossMergeGapVeryLongMm"/>.</summary>
    public const double RoomCrossMergeVeryLongLineMm = 5000.0;

    /// <summary>База лестницы проб GetRoomAtPoint (×1/×2/×3 = 50/100/150 мм) для inward-нормали (2c.1).</summary>
    public const double RoomInteriorStepMm = 50.0;

    /// <summary>Пара проб ±порога от mid finish-линии через IsPointInsidePolygon (2c.1).</summary>
    public const double RoomPolygonProbeMm = 150.0;

    // ── Расчётные функции ──────────────────────────────────────────────────

    /// <summary>
    /// Max gap вдоль оси при cross-room merge (2c') — ступень по длине **большей** из пары линий:
    /// &gt; <see cref="RoomCrossMergeVeryLongLineMm"/> → <see cref="RoomCrossMergeGapVeryLongMm"/>;
    /// иначе &gt; <see cref="RoomCrossMergeLongLineMm"/> → <see cref="RoomCrossMergeGapLongMm"/>;
    /// иначе <see cref="RoomCrossMergeGapMm"/>.
    /// Длинная линия — уже подтверждённая размерная ось, ей позволено перепрыгнуть больший разрыв;
    /// цель — оставить наиболее длинные цепочки. Δperp этой шкале не подчиняется (структурный допуск).
    /// </summary>
    /// <param name="longestLineMm">Длина большей из двух сливаемых линий, мм.</param>
    public static double ResolveCrossMergeGapMm(double longestLineMm)
    {
        if (longestLineMm > RoomCrossMergeVeryLongLineMm)
        {
            return RoomCrossMergeGapVeryLongMm;
        }

        return longestLineMm > RoomCrossMergeLongLineMm
            ? RoomCrossMergeGapLongMm
            : RoomCrossMergeGapMm;
    }

    /// <summary>
    /// Отступ room-цепочки внутрь помещения. Главное правило — положение offset-линии
    /// относительно грани: линия лежит от грани по inward-нормали (внутрь помещения),
    /// поэтому правее грани — нормаль с X &gt; 0, ниже грани — с Y &lt; 0 → база
    /// <see cref="RoomOffsetBaseRightOrBelowMm"/>, иначе <see cref="RoomOffsetBaseLeftOrAboveMm"/>.
    /// Направление грани может иметь любой уклон — сравниваются компоненты нормали, а не углы.
    /// Компоненты передаются отдельно, чтобы Core оставался без зависимостей от Revit API.
    /// К базе добавляется ровно одна поправка — первое совпавшее условие else-if цепочки:
    /// площадь &lt; <see cref="RoomOffsetSmallAreaM2"/> → <see cref="RoomOffsetSmallMm"/>;
    /// иначе площадь &gt; <see cref="RoomOffsetMediumAreaM2"/> → <see cref="RoomOffsetLargeMm"/>;
    /// иначе длина линии &gt; <see cref="RoomOffsetLongLineLengthMm"/> → <see cref="RoomOffsetLongLineDeltaMm"/>;
    /// иначе длина линии &lt; <see cref="RoomOffsetShortLineLengthMm"/> → <see cref="RoomOffsetShortLineDeltaMm"/>;
    /// иначе поправки нет (<see cref="RoomOffsetMediumDeltaMm"/>).
    /// Единственное место правки таблицы.
    /// </summary>
    /// <param name="roomAreaM2">Площадь помещения в м².</param>
    /// <param name="faceLengthMm">Длина finish-грани (линии) в мм.</param>
    /// <param name="inwardNormalX">X-компонента inward-нормали грани (внутрь помещения).</param>
    /// <param name="inwardNormalY">Y-компонента inward-нормали грани.</param>
    /// <param name="baseOffsetMm">База отступа (450/150) — выводится наружу для отладочного лога.</param>
    public static double ResolveRoomOffsetMm(double roomAreaM2, double faceLengthMm, double inwardNormalX, double inwardNormalY, out double baseOffsetMm)
    {
        baseOffsetMm = inwardNormalX > 0 || inwardNormalY < 0
            ? RoomOffsetBaseRightOrBelowMm
            : RoomOffsetBaseLeftOrAboveMm;

        // Ровно одна поправка по else-if цепочке: площадь приоритетнее длины.
        double stepDeltaMm;

        if (roomAreaM2 < RoomOffsetSmallAreaM2)
        {
            stepDeltaMm = RoomOffsetSmallMm;
        }
        else if (roomAreaM2 > RoomOffsetMediumAreaM2)
        {
            stepDeltaMm = RoomOffsetLargeMm;
        }
        else if (faceLengthMm > RoomOffsetLongLineLengthMm)
        {
            stepDeltaMm = RoomOffsetLongLineDeltaMm;
        }
        else if (faceLengthMm < RoomOffsetShortLineLengthMm)
        {
            stepDeltaMm = RoomOffsetShortLineDeltaMm;
        }
        else
        {
            stepDeltaMm = RoomOffsetMediumDeltaMm;
        }

        return baseOffsetMm + stepDeltaMm;
    }
}
