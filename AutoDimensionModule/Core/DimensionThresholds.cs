namespace AutoDimensionModule.Core;

// Умолчания. Settings перезаписывает их из AutoDimensionAlgorithm.xml в начале прогона.
internal static class DimensionThresholds
{
    public static double PerimeterGridMarginMm { get; set; } = 1000.0;
    public static double PerimeterGridCellMm { get; set; } = 100.0;
    public static double PerimeterMinFacadeLengthMm { get; set; } = 300.0;
    // Слоёв пакета, включая наружную кожу flood.
    public static int PerimeterFacadeMaxWythes { get; set; } = 5;

    public static double PerimeterOffsetMm { get; set; } = 1000.0;
    // Контур — наружная грань крайней стены ≥ порога; тоньше грань не задаёт.
    // Тот же порог — несущая для выравнивания обшивки и слияния осей.
    public static double PerimeterContourGuideMinWidthMm { get; set; } = 25.0;
    // Короче порога — грань задаёт самая длинная подходящая стена.
    public static double PerimeterContourGuideMinLengthMm { get; set; } = 1000.0;
    public static double ContourCollinearPerpMm { get; set; } = 500.0;
    // Along-gap склейки коллинеарных: периметр и комнаты.
    public static double CollinearGapMm { get; set; } = 500.0;
    public static double ContourRayMaxExtensionMm { get; set; } = 1500.0;
    public static double ContourFacadeExtendMaxMm { get; set; } = 5000.0;
    public static double ContourMinTurnSin { get; set; } = 0.5;
    // Параллельность контура периметра, не room-конвейер.
    public static double ContourParallelToleranceDeg { get; set; } = 3.0;
    public static double ContourParallelStubMaxDeg { get; set; } = 10.0;
    public static double ColumnAxisMinAspectRatio { get; set; } = 2.0;

    // Вес стены, первое совпадение (BoundaryWeightResolver): составная ≥ Insulation → Brickwork;
    // не составная ≤ Insulation → Insulation; ≤ InsulationLayers и один слой-прослойка → Insulation;
    // ≤ Brickwork и слоёв ≥ 2 → Brickwork; толще Insulation: пустой параметр или «кладка» → Brickwork,
    // «бетон» → Auxiliary; иначе Auxiliary.
    public static double InsulationByWidthMaxMm { get; set; } = 50.0;
    public static double InsulationLayersByWidthMaxMm { get; set; } = 100.0;
    public static double BrickworkByWidthMaxMm { get; set; } = 300.0;

    // Концы ближе порога — один угол после round-trip. Периметр и стыки Id.
    public const double CornerJoinMm = 1.0;
    // Квадрат ElementId на секущей. Середина части — ближайший хост; угол — все хосты квадрата.
    public static double BoundaryIdPlanProbeSizeMm { get; set; } = 150.0;
    // Длинная хорда IFC делится на равные части около этой длины.
    public static double FinishProbeStepMm { get; set; } = 1000.0;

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
    public static double RoomInteriorStepMm { get; set; } = 50.0;
    public static double RoomPolygonProbeMm { get; set; } = 150.0;

    // Мин. длина ±X/±Y по весу. Диагональ — ×2. Invisible снимается всегда.
    public static double InsulationMinLengthMm { get; set; } = 50.0;
    public static double RoomHoleMinLengthMm { get; set; } = 100.0;
    public static double BrickworkMinLengthMm { get; set; } = 200.0;
    public static double AuxiliaryMinLengthMm { get; set; } = 300.0;

    // |Δperp| одной комнаты. Вдоль шаг не ограничивает.
    public static double RoomMergePerpMm { get; set; } = 300.0;

    public static double RoomOffsetBaseRightOrBelowMm { get; set; } = 500.0;
    public static double RoomOffsetBaseLeftOrAboveMm { get; set; } = 250.0;
    public static double RoomOffsetSmallAreaM2 { get; set; } = 5.0;
    public static double RoomOffsetMediumAreaM2 { get; set; } = 10.0;
    public static double RoomOffsetLargeAreaM2 { get; set; } = 15.0;
    public static double RoomOffsetWideGapMm { get; set; } = 1500.0;
    public static double RoomOffsetWideGapCorrectionMm { get; set; } = 50.0;
    public static double RoomOffsetMidGapMm { get; set; } = 3000.0;
    public static double RoomOffsetMidGapCorrectionMm { get; set; } = 100.0;
    public static double RoomOffsetFarGapMm { get; set; } = 5000.0;
    public static double RoomOffsetFarGapCorrectionMm { get; set; } = 150.0;
    // Стены целей отверстия и WallGapMm строго толще порога.
    public static double WallReachMinWidthMm { get; set; } = 15.0;
    // Число частей — как у пробника грани: длина части ближе всего к шагу.
    public static double WallGapSampleStepMm { get; set; } = 1000.0;

    public static double ResolveRoomOffsetMm(double inwardNormalX, double inwardNormalY)
    {
        bool rightOrBelow = inwardNormalX > 0 || inwardNormalY < 0;
        return rightOrBelow ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;
    }

    // Старшая подходящая ступень, не сумма. int.MaxValue — стены нет.
    public static double ResolveRoomOffsetGapCorrectionMm(double isoperimetricAreaM2, int wallGapMm)
    {
        if (wallGapMm == int.MaxValue)
        {
            return 0;
        }

        if (isoperimetricAreaM2 > RoomOffsetLargeAreaM2 && wallGapMm > RoomOffsetFarGapMm)
        {
            return RoomOffsetFarGapCorrectionMm;
        }

        if (isoperimetricAreaM2 > RoomOffsetMediumAreaM2 && wallGapMm > RoomOffsetMidGapMm)
        {
            return RoomOffsetMidGapCorrectionMm;
        }

        if (isoperimetricAreaM2 > RoomOffsetSmallAreaM2 && wallGapMm > RoomOffsetWideGapMm)
        {
            return RoomOffsetWideGapCorrectionMm;
        }

        return 0;
    }

    // Ровно порог берётся. Стена в пределе важнее Grid.
    public static double ReachMinWidthMm { get; set; } = 50.0;
    // Дальше ось Grid не берётся. Конец останавливается на оси.
    public static double ReachMaxMm { get; set; } = 3000.0;
    // Дальше стена не берётся. За ось — ReachPastWallMm.
    public static double ReachWallMaxMm { get; set; } = 1500.0;
    // Нет стены в пределе — конец не удлиняется.
    public static double ReachPastWallMm { get; set; } = 150.0;

    // |Δperp| по весу. Разный вес — среднее; одно помещение — плюс добавка.
    public static double InsulationMergePerpMm { get; set; } = 1500.0;
    public static double RoomHoleMergePerpMm { get; set; } = 1000.0;
    public static double BrickworkMergePerpMm { get; set; } = 750.0;
    public static double AuxiliaryMergePerpMm { get; set; } = 500.0;
    public static double SameRoomMergePerpExtraMm { get; set; } = 500.0;
    // 07 и 10: склейка, только если WallGapMm новой оси ≥ порога.
    public static double MergeMinWallGapMm { get; set; } = 1000.0;

    public static double MaxMergePerpMm => Math.Max(
        Math.Max(InsulationMergePerpMm, RoomHoleMergePerpMm),
        Math.Max(BrickworkMergePerpMm, AuxiliaryMergePerpMm)) + SameRoomMergePerpExtraMm;

    // |среднее| DimLineScore меньше доли — ничья, остаются обе.
    public static double DimLineScoreTieShare { get; set; } = 0.02;
    // Зазор поперёк оси у любой встречной пары.
    public static double OppositePairMaxPerpMm { get; set; } = 1500.0;
    // Ближе порога поперёк — одна ось, самая дальняя вдоль нормали сдвига.
    public static double OppositeCollinearPerpMm { get; set; } = 150.0;
    // RoomHole на встречных продолжает прямую с зазором CollinearGapMm × 3.
    public static double OppositeHoleAlongGapMm => CollinearGapMm * 3;
    // Выступ короткой линии внутри встречной покрывающей.
    public static double FilterLengthToleranceMm { get; set; } = 500.0;
    // 10: |Δperp| отверстий без общей комнаты. 08: |Δperp| вложенной с той же нормалью сдвига.
    public static double FilterPairMaxPerpMm { get; set; } = 1500.0;

    public static bool IsInsideCoverAlongMm(double coverMinMm, double coverMaxMm, double innerMinMm, double innerMaxMm) =>
        coverMaxMm - coverMinMm >= innerMaxMm - innerMinMm
        && coverMinMm - innerMinMm <= FilterLengthToleranceMm
        && innerMaxMm - coverMaxMm <= FilterLengthToleranceMm
        && coverMaxMm - innerMinMm > 0
        && innerMaxMm - coverMinMm > 0;

    // Вынос каждого конца перед NewDimension. Merge, отсев и Id не меняет.
    public static double DimensionLineOverhangMm { get; set; } = 150.0;
    // Outline вокруг линии. Колонна — Intersects; стена ещё параллельна или перпендикулярна линии.
    public static double DimensionIdOutlineMm { get; set; } = 150.0;
    // Близкие параллельные грани: тоньше, при равенстве длиннее. Grid в том же зазоре проигрывает стене.
    // Выемка той же стены: Δalong + порог < max(Thickness). Два торца короче Thickness + порог снимаются оба.
    public static double NearbyParallelFaceMm { get; set; } = 25.0;
    // Поперечная дальность грани = множитель × PerimeterOffsetMm, по UV-коробке, не по центру.
    public static double FaceOffsetReachFactor { get; set; } = 3;

    internal static bool FaceIsWithinOffsetReach(double perpDistance, double offset) =>
        perpDistance <= (offset * FaceOffsetReachFactor) + 1e-9;
}
