namespace AutoDimensionModule.Core;

/// <summary>Числовые пороги и отступы (мм). Единственное место правки.</summary>
public static class DimensionThresholds
{
    // ── Наружный периметр (flood-fill) ──────────────────────────────────────────────

    /// <summary>Запас сетки flood-fill за габаритом плана — стартовая зона BFS «снаружи».</summary>
    public const double PerimeterGridMarginMm = 1000.0;

    /// <summary>Размер ячейки flood-fill; выступы мельче удвоенной ячейки невидимы.</summary>
    public const double PerimeterGridCellMm = 100.0;

    /// <summary>Мин. наружная длина стены для периметра; короче — проверяется целиком.</summary>
    public const double PerimeterMinFacadeLengthMm = 300.0;

    // ── Размеры периметра / debug-контур ───────────────────────────────────────────

    /// <summary>Отступ чёрной debug-линии периметра наружу от оси (1c).</summary>
    public const double PerimeterOffsetMm = 1000.0;

    /// <summary>Запас конца room-линии, если перпендикулярной стены на пути нет (2c.6).</summary>
    public const double EndpointGapMm = 200.0;

    /// <summary>Max Δperp при слиянии коллинеарных осей и порог «natural» удлинения угла контура.</summary>
    public const double ContourCollinearPerpMm = 500.0;

    /// <summary>Max зазор вдоль оси при слиянии коллинеарных участков (мост через колонну/разрыв).</summary>
    public const double ContourCollinearGapMm = 1500.0;

    /// <summary>Максимальное продление/обрезка конца сегмента до сопряжения с непараллельным соседом.</summary>
    public const double ContourRayMaxExtensionMm = 1500.0;

    /// <summary>Продление фасадных осей до пересечения при разрыве у дуги (fallback сопряжения).</summary>
    public const double ContourFacadeExtendMaxMm = 5000.0;

    /// <summary>Мин. |sin| угла между соседями для сопряжения. 0.5 = sin 30° → поворот [30°, 150°].</summary>
    public const double ContourMinTurnSin = 0.5;

    /// <summary>Max отклонение стороны контура от направления оси стены.</summary>
    public const double ContourParallelToleranceDeg = 3.0;

    /// <summary>Max угол между осями для отсечения короткого параллельного stub.</summary>
    public const double ContourParallelStubMaxDeg = 10.0;

    /// <summary>Min aspect max/min плана колонны для debug-оси: max ≥ min × ratio.</summary>
    public const double ColumnAxisMinAspectRatio = 2.0;

    // ── Room Bounding по толщине стены ──────────────────────────────────────────────

    /// <summary>Порог толщины для фильтра hiddenThin (2b').</summary>
    public const double RoomBoundingWallMinWidthMm = 50.0;

    /// <summary>Порог включения Room Bounding по толщине стены (1.5).</summary>
    public const double RoomBoundingWallOnMinWidthMm = 100.0;

    // ── Finish-контур помещений + merge ──────────────────────────────────────────────

    /// <summary>Merge finish-границ внутри комнаты: max Δperp и max gap вдоль оси.</summary>
    public const double FinishBoundaryMergeMm = 300.0;

    /// <summary>Допуск сопоставления IFC-кривой и BoundarySegment по ElementId.</summary>
    public const double ElementMatchToleranceMm = 300.0;

    // ── Пост-фильтры после merge (short / hiddenThin / sharedSmall) ────────────────────────────────────

    /// <summary>После merge finish-границ: сегменты короче порога отсекаются (кроме утеплителя).</summary>
    public const double MinMergedBoundaryMm = 100.0;

    /// <summary>Площадь (м²), ниже которой применяется фильтр shared-стен; не связано с площадями отступа.</summary>
    public const double SmallRoomAreaM2 = 10.0;

    /// <summary>Допуск сравнения длин merged-линий одной shared-стены с обеих сторон.</summary>
    public const double SharedBoundaryLengthToleranceMm = 300.0;

    /// <summary>Линии-разделители помещений длиннее порога не учитываются — без размерной информации.</summary>
    public const double RoomSeparationMaxKeepMm = 1000.0;

    // ── Offset внутрь помещения + cross-room merge ──────────────────────────────────────────

    /// <summary>Merge offset-линий: max Δperp (per-room и cross-room); max gap — только per-room.</summary>
    public const double RoomOffsetMergeMm = 300.0;

    /// <summary>База отступа, когда offset-линия правее (X+) или ниже (Y-) грани (2c).</summary>
    public const double RoomOffsetBaseRightOrBelowMm = 500.0;

    /// <summary>База отступа, когда offset-линия расположена левее или выше грани помещения.</summary>
    public const double RoomOffsetBaseLeftOrAboveMm = 250.0;

    /// <summary>Поправка к базе для ступени «малое» (площадь < RoomOffsetSmallAreaM2).</summary>
    public const double RoomOffsetSmallMm = -50.0;

    /// <summary>Поправка для ступени «среднее» (площадь от 5 до 10 м² включительно).</summary>
    public const double RoomOffsetMediumDeltaMm = 0.0;

    /// <summary>Поправка к базе для ступени «большое» (площадь > RoomOffsetMediumAreaM2).</summary>
    public const double RoomOffsetLargeMm = 50.0;

    /// <summary>Поправка для длинных линий (длина > RoomOffsetLongLineLengthMm).</summary>
    public const double RoomOffsetLongLineDeltaMm = 50.0;

    /// <summary>Поправка для коротких линий (длина < RoomOffsetShortLineLengthMm).</summary>
    public const double RoomOffsetShortLineDeltaMm = -50.0;

    /// <summary>Порог «длинной» линии: длина выше даёт поправку LongLineDelta.</summary>
    public const double RoomOffsetLongLineLengthMm = 3000.0;

    /// <summary>Порог «короткой» линии: длина ниже даёт поправку ShortLineDelta.</summary>
    public const double RoomOffsetShortLineLengthMm = 1000.0;

    /// <summary>Верхняя граница площади ступени «малое» (исключительно).</summary>
    public const double RoomOffsetSmallAreaM2 = 5.0;

    /// <summary>Порог площади ступени «большое» (ровно 10 м² остаётся в «среднем»); не связано с SmallRoomAreaM2.</summary>
    public const double RoomOffsetMediumAreaM2 = 10.0;

    /// <summary>База gap вдоль оси при cross-room merge (колонна, простенок); растёт по длине линий.</summary>
    public const double RoomCrossMergeGapMm = 500.0;

    /// <summary>Gap ступени «длинная линия» (длиннейшая > RoomCrossMergeLongLineMm).</summary>
    public const double RoomCrossMergeGapLongMm = 1000.0;

    /// <summary>Gap ступени «очень длинная линия»; верхняя граница шкалы.</summary>
    public const double RoomCrossMergeGapVeryLongMm = 1500.0;

    /// <summary>Порог длины, поднимающий ступень gap до GapLong.</summary>
    public const double RoomCrossMergeLongLineMm = 3000.0;

    /// <summary>Порог длины, поднимающий ступень gap до GapVeryLong.</summary>
    public const double RoomCrossMergeVeryLongLineMm = 5000.0;

    /// <summary>База лестницы проб GetRoomAtPoint (×1/×2/×3 = 50/100/150 мм) для inward-нормали (2c.1).</summary>
    public const double RoomInteriorStepMm = 50.0;

    /// <summary>Пара проб ±порога от mid finish-линии через IsPointInsidePolygon (2c.1).</summary>
    public const double RoomPolygonProbeMm = 150.0;

    // ── Расчётные функции ──────────────────────────────────────────────────

    /// <summary>Gap cross-room merge по длине большей линии: > 5000 мм → 1500; > 3000 мм → 1000; иначе 500.</summary>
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

    /// <summary>Отступ room-линии внутрь: база 500/250 по стороне грани + ровно одна поправка else-if (площадь, затем длина).</summary>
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
