namespace AutoDimensionModule.Core;

/// <summary>
/// Пороги и отступы (мм, кроме отмеченных) — редактировать вручную перед сборкой.
/// Используются merge finish-границ, offset-цепочек и отладочной отрисовки.
/// </summary>
public static class PlanDimensionThresholds
{
    /// <summary>Merge finish-границ и отладочных линий: max Δperp и max gap вдоль оси.</summary>
    public const double FinishBoundaryMergeMm = 100.0;

    /// <summary>Collinear gap для кластеризации периметральных стен.</summary>
    public const double PerimeterCollinearGapMm = 200.0;

    /// <summary>Размер ячейки flood-fill для поиска наружного периметра.</summary>
    public const double PerimeterGridCellMm = 300.0;

    /// <summary>
    /// Минимальная длина стены, смотрящая наружу по данным flood-fill, для попадания в периметр.
    /// Стены короче порога проверяются целиком (нужна вся длина).
    /// </summary>
    public const double PerimeterMinFacadeLengthMm = 500.0;

    /// <summary>
    /// Минимальная ДОЛЯ длины оси стены, открытая наружу, для осей длиннее PerimeterMinFacadeLengthMm.
    /// Фасадная стена открыта почти целиком; внутренняя у локальной протечки/ниши набирает
    /// абсолютный порог 500 мм малой долей длинной оси — и отсекается этим долевым порогом.
    /// </summary>
    public const double PerimeterFacadeRatio = 0.5;

    /// <summary>
    /// Max |Δperp| наружных граней в одном сегменте периметральной цепочки;
    /// при превышении — обрыв и новый сегмент от опорной наружной грани.
    /// </summary>
    public const double PerimeterFacadeToleranceMm = 500.0;

    /// <summary>Отступ dimension-цепочки периметра наружу от фасадных граней.</summary>
    public const double PerimeterOffsetMm = 1000.0;

    /// <summary>Отступ dimension-/отладочной линии от finish-границы внутрь помещения.</summary>
    public const double RoomOffsetMm = 300.0;

    /// <summary>После merge finish-границ: сегменты короче порога отсекаются до offset (кроме утеплителя).</summary>
    public const double MinMergedBoundaryMm = 100.0;

    /// <summary>Сопоставление IFC-кривой и <c>BoundarySegment</c> по ElementId.</summary>
    public const double ElementMatchToleranceMm = 300.0;

    /// <summary>
    /// Порог Room Bounding: &lt; — off, &gt; — on, ≈ — не трогать.
    /// Витражи (Curtain) не трогаются. Утеплитель — всегда on.
    /// </summary>
    public const double RoomBoundingWallMinWidthMm = 100.0;

    /// <summary>Нижняя граница толщины стены-утеплителя (мм), включительно.</summary>
    public const double InsulationWallMinWidthMm = 50.0;

    /// <summary>Верхняя граница толщины стены-утеплителя (мм), включительно.</summary>
    public const double InsulationWallMaxWidthMm = 150.0;

    /// <summary>Площадь помещения (м²): ниже — фильтр shared-стен после merge (только сторона малого).</summary>
    public const double SmallRoomAreaM2 = 10.0;

    /// <summary>
    /// Допуск сравнения длин merged-линий одной shared-стены с обеих сторон (мм).
    /// Совпали — сторона малого помещения дублирует соседа, отбрасывается (sharedSmall).
    /// </summary>
    public const double SharedBoundaryLengthToleranceMm = 500.0;

    /// <summary>Допуск стыковки refs на концах dimension-цепочки.</summary>
    public const double EndpointGapMm = 200.0;

    /// <summary>
    /// Слияние вершин графа debug-контура периметра (углы / стыки осей).
    /// Отдельно от <see cref="EndpointGapMm"/>: временные 50 мм рвут внешнее кольцо и уводят
    /// рёбра в dead-end prune до поиска цикла.
    /// </summary>
    public const double ContourVertexMergeMm = 300.0;

    /// <summary>
    /// Мост через разрыв в прямом участке внешнего кольца debug-контура. Разрыв даёт периметральный
    /// элемент без прямой оси (витраж, криволинейная стена, колонна) — в граф он не попадает.
    /// Сшиваются только тупики на одной прямой, смотрящие друг на друга, поэтому порог задаёт
    /// ширину проёма (входная группа / витражная вставка). Больше — риск перемкнуть план насквозь.
    /// </summary>
    public const double ContourGapBridgeMm = 1500.0;

    /// <summary>
    /// Отступ пробы от торца стены внутрь оси при поиске торцевой грани (см. TryGetClosestParallelFace,
    /// fallback без View3D в документе). В самой точке торца дистанция до его грани ~0 и может уйти
    /// в минус от геометрии стыка стен.
    /// </summary>
    public const double EndCapProbeInsetMm = 10.0;

    /// <summary>Отступ начала луча снаружи торца стены при поиске торцевой грани через ReferenceIntersector.</summary>
    public const double EndCapRayMarginMm = 50.0;

    /// <summary>
    /// Шаг от finish-линии для проверки «внутри полигона» контура (геометрия, не GetRoomAtPoint).
    /// База для лестницы проб GetRoomAtPoint: ×1 → ×2 → ×3 (50 → 100 → 150 мм).
    /// </summary>
    public const double RoomInteriorStepMm = 50.0;

    /// <summary>Единственная проба IsPointInsidePolygon от finish-линии (полигон известен точно).</summary>
    public const double RoomPolygonProbeMm = 150.0;
}
