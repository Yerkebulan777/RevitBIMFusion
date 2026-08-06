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

    // ── Кластеры коллинеарных стен периметра ──────────────────────────────────────

    /// <summary>Collinear gap для кластеризации периметральных стен.</summary>
    public const double PerimeterCollinearGapMm = 200.0;

    /// <summary>Max |Δperp| наружных граней в одном сегменте периметральной цепочки.</summary>
    public const double PerimeterFacadeToleranceMm = 500.0;

    // ── Размеры периметра / debug-контур ───────────────────────────────────────────

    /// <summary>Отступ dimension-цепочки периметра наружу от фасадных граней.</summary>
    public const double PerimeterOffsetMm = 1000.0;

    /// <summary>Удлинение чёрной debug-линии периметра с каждого конца после offset.</summary>
    public const double PerimeterOffsetLineExtensionMm = 150.0;

    /// <summary>Допуск стыковки refs на концах dimension-цепочки.</summary>
    public const double EndpointGapMm = 200.0;

    /// <summary>
    /// Отступ пробы от торца стены внутрь оси при поиске торцевой грани
    /// (в самой точке торца дистанция до грани ~0).
    /// </summary>
    public const double EndCapProbeInsetMm = 10.0;

    /// <summary>Отступ начала луча снаружи торца стены при поиске торцевой грани через ReferenceIntersector.</summary>
    public const double EndCapRayMarginMm = 50.0;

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

    /// <summary>Порог толщины для <c>hiddenThin</c> и критерия утеплителя.</summary>
    public const double RoomBoundingWallMinWidthMm = 50.0;

    /// <summary>Порог включения Room Bounding: <c>Width</c> ≥.</summary>
    public const double RoomBoundingWallOnMinWidthMm = 100.0;

    /// <summary>Нижняя граница толщины стены-утеплителя (мм), включительно.</summary>
    public const double InsulationWallMinWidthMm = 50.0;

    /// <summary>Верхняя граница толщины стены-утеплителя (мм), включительно.</summary>
    public const double InsulationWallMaxWidthMm = 150.0;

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

    /// <summary>Merge offset-линий (per-room и cross-room): max Δperp и max gap.</summary>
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
    public const double RoomOffsetSmallDeltaMm = -50.0;

    /// <summary>
    /// Поправка к базе для ступени «среднее» (площадь от <see cref="RoomOffsetSmallAreaM2"/>
    /// до <see cref="RoomOffsetMediumAreaM2"/> включительно).
    /// </summary>
    public const double RoomOffsetMediumDeltaMm = 0.0;

    /// <summary>Поправка к базе для ступени «большое» (площадь &gt; <see cref="RoomOffsetMediumAreaM2"/>).</summary>
    public const double RoomOffsetLargeDeltaMm = 50.0;

    /// <summary>Доп. поправка к базе для длинных линий (длина &gt; <see cref="RoomOffsetLongLineLengthMm"/>).</summary>
    public const double RoomOffsetLongLineDeltaMm = 25.0;

    /// <summary>Доп. поправка к базе для коротких линий (длина &lt; <see cref="RoomOffsetShortLineLengthMm"/>).</summary>
    public const double RoomOffsetShortLineDeltaMm = -25.0;

    /// <summary>Порог «длинной» линии: длина &gt; порога даёт <see cref="RoomOffsetLongLineDeltaMm"/>.</summary>
    public const double RoomOffsetLongLineLengthMm = 3000.0;

    /// <summary>Порог «короткой» линии: длина &lt; порога даёт <see cref="RoomOffsetShortLineDeltaMm"/>.</summary>
    public const double RoomOffsetShortLineLengthMm = 1000.0;

    /// <summary>Верхняя граница площади (м²) ступени <see cref="RoomOffsetSmallDeltaMm"/>, исключительно.</summary>
    public const double RoomOffsetSmallAreaM2 = 5.0;

    /// <summary>
    /// Порог площади (м²) ступени «большое»: площадь &gt; порога (ровно 10 м² остаётся в «среднем»).
    /// Не связано с <see cref="SmallRoomAreaM2"/> — совпадает случайно, правь раздельно.
    /// </summary>
    public const double RoomOffsetMediumAreaM2 = 10.0;

    /// <summary>
    /// Удлинение per-room offset-линии на каждом конце перед cross-room merge —
    /// запас перекрытия концов соседних цепочек через разрыв.
    /// </summary>
    public const double RoomOffsetLineExtensionMm = 150.0;

    /// <summary>
    /// Merge offset-линий разных помещений (cross-room): max gap вдоль оси —
    /// перепрыгнуть остаток разрыва между сегментами (колонна, простенок).
    /// </summary>
    public const double RoomCrossMergeGapMm = 500.0;

    /// <summary>Шаг от finish-линии для проверки «внутри полигона»; база лестницы проб.</summary>
    public const double RoomInteriorStepMm = 50.0;

    /// <summary>Единственная проба IsPointInsidePolygon от finish-линии.</summary>
    public const double RoomPolygonProbeMm = 150.0;

    // ── Расчётные функции ──────────────────────────────────────────────────

    /// <summary>
    /// Отступ room-цепочки внутрь помещения. Главное правило — положение offset-линии
    /// относительно грани: линия лежит от грани по inward-нормали (внутрь помещения),
    /// поэтому правее грани — нормаль с X &gt; 0, ниже грани — с Y &lt; 0 → база
    /// <see cref="RoomOffsetBaseRightOrBelowMm"/>, иначе <see cref="RoomOffsetBaseLeftOrAboveMm"/>.
    /// Направление грани может иметь любой уклон — сравниваются компоненты нормали, а не углы.
    /// Компоненты передаются отдельно, чтобы Core оставался без зависимостей от Revit API.
    /// Дополнительно — поправка ступени по площади
    /// (<see cref="RoomOffsetSmallDeltaMm"/> / <see cref="RoomOffsetMediumDeltaMm"/> / <see cref="RoomOffsetLargeDeltaMm"/>)
    /// и поправка по длине линии (<see cref="RoomOffsetLongLineDeltaMm"/> / <see cref="RoomOffsetShortLineDeltaMm"/>).
    /// Единственное место правки таблицы.
    /// </summary>
    /// <param name="roomAreaM2">Площадь помещения в м².</param>
    /// <param name="faceLengthMm">Длина finish-грани (линии) в мм.</param>
    /// <param name="inwardNormalX">X-компонента inward-нормали грани (внутрь помещения).</param>
    /// <param name="inwardNormalY">Y-компонента inward-нормали грани.</param>
    public static double ResolveRoomOffsetMm(double roomAreaM2, double faceLengthMm, double inwardNormalX, double inwardNormalY)
    {
        double baseOffsetMm = inwardNormalX > 0 || inwardNormalY < 0
            ? RoomOffsetBaseRightOrBelowMm
            : RoomOffsetBaseLeftOrAboveMm;

        double areaDeltaMm = roomAreaM2 < RoomOffsetSmallAreaM2
            ? RoomOffsetSmallDeltaMm
            : roomAreaM2 > RoomOffsetMediumAreaM2 ? RoomOffsetLargeDeltaMm : RoomOffsetMediumDeltaMm;

        double lengthDeltaMm = faceLengthMm > RoomOffsetLongLineLengthMm
            ? RoomOffsetLongLineDeltaMm
            : faceLengthMm < RoomOffsetShortLineLengthMm ? RoomOffsetShortLineDeltaMm : 0.0;

        return baseOffsetMm + areaDeltaMm + lengthDeltaMm;
    }
}
