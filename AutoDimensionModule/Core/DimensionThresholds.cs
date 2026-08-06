namespace AutoDimensionModule.Core;

/// <summary>
/// Пороги и отступы (мм, кроме отмеченных) — редактировать вручную перед сборкой.
/// Единственное место всех числовых порогов конвейера — см. группировку по шагам
/// <see href="../../Docs/AutoDimension.md">Docs/AutoDimension.md</see>.
/// </summary>
public static class DimensionThresholds
{
    // ── Шаг 1 — наружный периметр (flood-fill) ─────────────────────────────

    /// <summary>Запас сетки flood-fill за габаритом плана — стартовая зона BFS «снаружи».</summary>
    public const double PerimeterGridMarginMm = 1000.0;

    /// <summary>
    /// Размер ячейки flood-fill для поиска наружного периметра. Задаёт разрешающую способность
    /// отбора: проба стоит в <c>max(полутолщина, ячейка) + ячейка</c> от оси, поэтому выступ мельче
    /// удвоенной ячейки невидим по построению. При 300 мм пропадали выступы до 600 мм.
    /// </summary>
    public const double PerimeterGridCellMm = 100.0;

    /// <summary>
    /// Минимальная длина стены, смотрящая наружу по данным flood-fill, для попадания в периметр.
    /// Стены короче порога проверяются целиком (нужна вся длина).
    /// Долевого порога нет: доля считалась по сумме на элемент, и Г-образная стена с внутренним
    /// плечом (оно раздувает ось, не давая наружной длины) садилась под порог — на П-образном плане
    /// так терялись 8 из 35 фасадных стен с долями 48–49 %.
    /// </summary>
    public const double PerimeterMinFacadeLengthMm = 300.0;

    // ── Шаг 1b — кластеры коллинеарных стен периметра ──────────────────────

    /// <summary>Collinear gap для кластеризации периметральных стен.</summary>
    public const double PerimeterCollinearGapMm = 200.0;

    /// <summary>
    /// Max |Δperp| наружных граней в одном сегменте периметральной цепочки;
    /// при превышении — обрыв и новый сегмент от опорной наружной грани.
    /// </summary>
    public const double PerimeterFacadeToleranceMm = 500.0;

    // ── Шаг 1c — размеры периметра / debug-контур ──────────────────────────

    /// <summary>Отступ dimension-цепочки периметра наружу от фасадных граней.</summary>
    public const double PerimeterOffsetMm = 1000.0;

    /// <summary>
    /// Удлинение чёрной debug-линии периметра с каждого конца после offset (шаг 1c).
    /// </summary>
    public const double PerimeterOffsetLineExtensionMm = 150.0;

    /// <summary>Допуск стыковки refs на концах dimension-цепочки.</summary>
    public const double EndpointGapMm = 200.0;

    /// <summary>
    /// Отступ пробы от торца стены внутрь оси при поиске торцевой грани (см. TryGetClosestParallelFace,
    /// fallback без View3D в документе). В самой точке торца дистанция до его грани ~0 и может уйти
    /// в минус от геометрии стыка стен.
    /// </summary>
    public const double EndCapProbeInsetMm = 10.0;

    /// <summary>Отступ начала луча снаружи торца стены при поиске торцевой грани через ReferenceIntersector.</summary>
    public const double EndCapRayMarginMm = 50.0;

    /// <summary>
    /// Max |Δperp| при слиянии коллинеарных осевых участков (шаг 1c)
    /// и порог «natural» удлинения угла в <c>WallContourRayCloser</c>.
    /// </summary>
    public const double ContourCollinearPerpMm = 500.0;

    /// <summary>
    /// Max зазор проекций вдоль оси при слиянии коллинеарных участков (шаг 1c) —
    /// мост через колонну / разрыв фасада (длина колонны до этого порога).
    /// </summary>
    public const double ContourCollinearGapMm = 1500.0;

    /// <summary>Максимальное продление/обрезка конца сегмента до точки сопряжения с непараллельным соседом (шаг 1c).</summary>
    public const double ContourRayMaxExtensionMm = 1500.0;

    /// <summary>
    /// Продление прямых чёрных фасадных осей до пересечения при разрыве у дуги (шаг 1c fallback),
    /// больше <see cref="ContourRayMaxExtensionMm"/> — типичный разрыв ~4000 мм.
    /// </summary>
    public const double ContourFacadeExtendMaxMm = 5000.0;

    /// <summary>
    /// Мин. |sin| угла между направлениями соседей для сопряжения (шаг 1c).
    /// 0.5 = sin 30° = sin 150° → допустимый поворот [30°, 150°].
    /// </summary>
    public const double ContourMinTurnSin = 0.5;

    /// <summary>Max отклонение стороны контура от сохранённого направления оси стены (шаг 1c).</summary>
    public const double ContourParallelToleranceDeg = 3.0;

    /// <summary>
    /// Max угол между осями для отсечения короткого параллельного stub (тесселяция дуговой стены
    /// вдоль уже замкнутого прямого участка контура).
    /// </summary>
    public const double ContourParallelStubMaxDeg = 10.0;

    /// <summary>
    /// Min aspect max/min плана колонны (XY геометрии FamilySymbol, кэш на тип) для debug-оси (шаг 1c):
    /// max(ширина, глубина) ≥ min(ширина, глубина) × ratio. Не world-AABB.
    /// </summary>
    public const double ColumnAxisMinAspectRatio = 2.0;

    // ── Шаг 1.5 — Room Bounding по толщине стены ────────────────────────────

    /// <summary>
    /// Порог толщины для <c>hiddenThin</c> (2b') и критерия утеплителя.
    /// Витражи (Curtain) и стены в Model Group на шаге 1.5 не трогаются. Утеплитель — всегда on.
    /// </summary>
    public const double RoomBoundingWallMinWidthMm = 50.0;

    /// <summary>Порог Room Bounding on: <c>Width</c> ≥ — включить (шаг 1.5).</summary>
    public const double RoomBoundingWallOnMinWidthMm = 100.0;

    /// <summary>Нижняя граница толщины стены-утеплителя (мм), включительно. Общий критерий шагов 1.5 и 2b'.</summary>
    public const double InsulationWallMinWidthMm = 50.0;

    /// <summary>Верхняя граница толщины стены-утеплителя (мм), включительно. Общий критерий шагов 1.5 и 2b'.</summary>
    public const double InsulationWallMaxWidthMm = 150.0;

    // ── Шаг 2b — finish-контур помещений + merge ────────────────────────────

    /// <summary>
    /// Merge finish-границ внутри комнаты (2b): max Δperp и max gap вдоль оси для коллинеарных /
    /// почти коллинеарных линий. Не путать с <see cref="RoomOffsetMergeMm"/> (2c/2c').
    /// </summary>
    public const double FinishBoundaryMergeMm = 300.0;

    /// <summary>Сопоставление IFC-кривой и <c>BoundarySegment</c> по ElementId.</summary>
    public const double ElementMatchToleranceMm = 300.0;

    // ── Шаг 2b' — пост-фильтры после merge (short / hiddenThin / sharedSmall) ─

    /// <summary>После merge finish-границ: сегменты короче порога отсекаются до offset (кроме утеплителя).</summary>
    public const double MinMergedBoundaryMm = 100.0;

    /// <summary>
    /// Площадь помещения (м²): ниже — фильтр shared-стен после merge (только сторона малого).
    /// Значение совпадает с <see cref="RoomOffsetMediumAreaM2"/> (2c) случайно — шаги независимы,
    /// правь раздельно.
    /// </summary>
    public const double SmallRoomAreaM2 = 10.0;

    /// <summary>
    /// Допуск сравнения длин merged-линий одной shared-стены с обеих сторон (мм).
    /// Совпали — сторона малого помещения дублирует соседа, отбрасывается (sharedSmall).
    /// </summary>
    public const double SharedBoundaryLengthToleranceMm = 300.0;

    /// <summary>
    /// После merge: линии по грани стен-разделителей помещений (OST_RoomSeparationLines) длиннее
    /// порога не учитываются — длинный разделитель, как правило, не несёт полезной размерной информации.
    /// </summary>
    public const double RoomSeparationMaxKeepMm = 1000.0;

    // ── Шаг 2c — offset внутрь помещения + cross-room merge ─────────────────

    /// <summary>
    /// Merge offset-линий (per-room 2c и Δperp cross-room 2c'): max Δperp и gap per-room.
    /// 300 мм — совпадает с <see cref="FinishBoundaryMergeMm"/> (2b): максимум склейки
    /// параллельных offset-линий (вторая параллельная грань — колонна, утеплитель 50–150 мм;
    /// комната 803: пары цепочек с Δperp 142–162 мм). Цена — усреднение MergedPerpOffset
    /// (середина min/max): при Δperp = 300 мм середина отстоит до 150 мм от каждой грани.
    /// Для debug-линий (2d) приемлемо; реальная расстановка цепляет refs к граням,
    /// а не к MergedPerpOffset.
    /// </summary>
    public const double RoomOffsetMergeMm = 300.0;

    /// <summary>
    /// Ступень отступа room-цепочки внутрь помещения — площадь &lt; <see cref="RoomOffsetSmallAreaM2"/>.
    /// См. таблицу ступеней в <see cref="ResolveRoomOffsetMm"/>.
    /// </summary>
    public const double RoomOffsetSmallMm = 400.0;

    /// <summary>Тот же отступ, ступень «среднее» (площадь &lt; <see cref="RoomOffsetMediumAreaM2"/>).</summary>
    public const double RoomOffsetMediumMm = 500.0;

    /// <summary>Тот же отступ, ступень «большое» (площадь ≥ <see cref="RoomOffsetMediumAreaM2"/>).</summary>
    public const double RoomOffsetLargeMm = 600.0;

    /// <summary>
    /// Max длина finish-грани (мм), при которой отступ фиксирован как <see cref="RoomOffsetShortFaceMm"/> —
    /// перекрывает ступени по площади (шаг 2c).
    /// </summary>
    public const double RoomOffsetShortFaceMaxLengthMm = 700.0;

    /// <summary>Отступ внутрь для короткой грани (длина ≤ <see cref="RoomOffsetShortFaceMaxLengthMm"/>).</summary>
    public const double RoomOffsetShortFaceMm = 350.0;

    /// <summary>Верхняя граница площади (м²) ступени <see cref="RoomOffsetSmallMm"/>, исключительно.</summary>
    public const double RoomOffsetSmallAreaM2 = 5.0;

    /// <summary>
    /// Верхняя граница площади (м²) ступени <see cref="RoomOffsetMediumMm"/>, исключительно.
    /// Значение совпадает с <see cref="SmallRoomAreaM2"/> (2b') случайно — шаги независимы, правь раздельно.
    /// </summary>
    public const double RoomOffsetMediumAreaM2 = 10.0;

    /// <summary>
    /// Удлинение per-room offset-линии на каждом конце вдоль оси перед cross-room merge (2c') —
    /// запас, чтобы концы соседних цепочек уверенно перекрывались/касались через разрыв
    /// (колонна, простенок), не полагаясь только на gap-порог <see cref="RoomCrossMergeGapMm"/>.
    /// </summary>
    public const double RoomOffsetLineExtensionMm = 150.0;

    /// <summary>
    /// Merge offset-линий РАЗНЫХ помещений (шаг 2c', после per-room группировки и удлинения
    /// <see cref="RoomOffsetLineExtensionMm"/>): только max gap вдоль оси — перепрыгнуть остаток
    /// разрыва между сегментами одного коридора (колонна, простенок). Δperp — тот же
    /// <see cref="RoomOffsetMergeMm"/> (300 мм), что и per-room 2c: при разных ступенях
    /// ResolveRoomOffsetMm (350/400/500/600 мм) у соседних помещений разность offset-линий может
    /// достигать 300 мм, и середина MergedPerpOffset (ResolveMiddlePerpOffset) отстоит до 150 мм
    /// от каждой грани — для debug-линий (2d) приемлемо; реальная расстановка цепляет refs
    /// к граням (Face.Intersect), а не к MergedPerpOffset.
    /// </summary>
    public const double RoomCrossMergeGapMm = 500.0;

    /// <summary>
    /// Шаг от finish-линии для проверки «внутри полигона» контура (геометрия, не GetRoomAtPoint).
    /// База для лестницы проб GetRoomAtPoint: ×1 → ×2 → ×3 (50 → 100 → 150 мм).
    /// </summary>
    public const double RoomInteriorStepMm = 50.0;

    /// <summary>Единственная проба IsPointInsidePolygon от finish-линии (полигон известен точно).</summary>
    public const double RoomPolygonProbeMm = 150.0;

    // ── Расчётные функции ────────────────────────────────────────────────

    /// <summary>
    /// Отступ room-цепочки внутрь помещения (шаг 2c). Короткая грань
    /// (длина ≤ <see cref="RoomOffsetShortFaceMaxLengthMm"/>) → <see cref="RoomOffsetShortFaceMm"/>;
    /// иначе ступень по площади. Единственное место правки таблицы.
    /// </summary>
    /// <param name="roomAreaM2">Площадь помещения в м² (<c>UnitManager.FootSqToMeterSq(room.Area)</c>).</param>
    /// <param name="faceLengthMm">Длина finish-грани в мм.</param>
    /// <returns>
    /// <see cref="RoomOffsetShortFaceMm"/> при длине ≤ <see cref="RoomOffsetShortFaceMaxLengthMm"/>;
    /// иначе <see cref="RoomOffsetSmallMm"/> / <see cref="RoomOffsetMediumMm"/> / <see cref="RoomOffsetLargeMm"/>
    /// по площади.
    /// </returns>
    public static double ResolveRoomOffsetMm(double roomAreaM2, double faceLengthMm)
    {
        if (faceLengthMm <= RoomOffsetShortFaceMaxLengthMm)
        {
            return RoomOffsetShortFaceMm;
        }

        return roomAreaM2 < RoomOffsetSmallAreaM2
            ? RoomOffsetSmallMm
            : roomAreaM2 < RoomOffsetMediumAreaM2 ? RoomOffsetMediumMm : RoomOffsetLargeMm;
    }
}
