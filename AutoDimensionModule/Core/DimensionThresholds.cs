using AutoDimensionModule.Models;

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

    /// <summary>Отступ чёрной debug-линии периметра наружу от оси.</summary>
    public const double PerimeterOffsetMm = 1000.0;

    /// <summary>Запас конца room-линии, если перпендикулярной стены на пути нет (шаг 10).</summary>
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

    /// <summary>Порог включения Room Bounding по толщине стены.</summary>
    public const double RoomBoundingWallOnMinWidthMm = 100.0;

    // ── Finish-контур помещений + единый merge ──────────────────────────────────────

    /// <summary>Единый merge finish-границ сквозь комнаты: max Δperp.</summary>
    public const double FinishBoundaryMergeMm = 300.0;

    /// <summary>Единый merge finish-границ: max gap вдоль оси — шире Δperp, добирает простенки и проёмы; merge идёт до отсева единым фильтром (шаг 9), видит все сегменты контура.</summary>
    public const double FinishBoundaryMergeGapMm = 1000.0;

    /// <summary>Допуск сопоставления IFC-кривой и BoundarySegment по ElementId.</summary>
    public const double ElementMatchToleranceMm = 300.0;

    // ── Единый фильтр после merge (по весу / sharedSmall) ────────────────────────────────────

    /// <summary>Минимальная итоговая длина смерженной линии (мм) по её весу: чем валиднее грань, тем
    /// короче она имеет право быть. Линия короче своего порога отсеивается (шаг 9.3).</summary>
    public static double MinLengthMmForWeight(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => 25.0,
        BoundaryWeight.Wall => 50.0,
        BoundaryWeight.Finish => 150.0,
        BoundaryWeight.Auxiliary => 1500.0,
        BoundaryWeight.Column => 3000.0,
        _ => 5000.0,
    };

    /// <summary>Площадь (м²), ниже которой применяется фильтр shared-стен; не связано с площадями отступа.</summary>
    public const double SmallRoomAreaM2 = 10.0;

    /// <summary>Допуск сравнения длин merged-линий одной shared-стены с обеих сторон.</summary>
    public const double SharedBoundaryLengthToleranceMm = 300.0;

    // ── Offset внутрь помещения ────────────────────────────────────────────────

    /// <summary>База отступа, когда offset-линия правее (X+) или ниже (Y-) грани.</summary>
    public const double RoomOffsetBaseRightOrBelowMm = 500.0;

    /// <summary>База отступа, когда offset-линия расположена левее или выше грани помещения.</summary>
    public const double RoomOffsetBaseLeftOrAboveMm = 250.0;

    /// <summary>Поправка к базе для ступени «малое» (площадь < RoomOffsetSmallAreaM2).</summary>
    public const double RoomOffsetSmallMm = -50.0;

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

    /// <summary>Порог площади ступени «большое» (ровно 10 м² — поправка площади 0); не связано с SmallRoomAreaM2.</summary>
    public const double RoomOffsetMediumAreaM2 = 10.0;

    /// <summary>База лестницы проб GetRoomAtPoint (×1/×2/×3 = 50/100/150 мм) для inward-нормали.</summary>
    public const double RoomInteriorStepMm = 50.0;

    /// <summary>Пара проб ±порога от mid finish-линии через IsPointInsidePolygon.</summary>
    public const double RoomPolygonProbeMm = 150.0;

    // ── Расчётные функции ──────────────────────────────────────────────────

    /// <summary>Отступ room-линии внутрь: база 500/250 по стороне грани + независимые if-поправки
    /// площади и длины (каждая сработавшая складывается с базой).</summary>
    public static double ResolveRoomOffsetMm(double roomAreaM2, double faceLengthMm, double inwardNormalX, double inwardNormalY)
    {
        double baseOffsetMm = inwardNormalX > 0 || inwardNormalY < 0 ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;

        // Каждая поправка — независимый if (без else-if): срабатывает при своём условии и складывается
        // с остальными; условия попарно взаимоисключающие — не более одной площади и одной длины (§8.2).
        double correctionMm = 0;

        if (roomAreaM2 < RoomOffsetSmallAreaM2)
        {
            correctionMm += RoomOffsetSmallMm;
        }
        if (roomAreaM2 > RoomOffsetMediumAreaM2)
        {
            correctionMm += RoomOffsetLargeMm;
        }
        if (faceLengthMm > RoomOffsetLongLineLengthMm)
        {
            correctionMm += RoomOffsetLongLineDeltaMm;
        }
        if (faceLengthMm < RoomOffsetShortLineLengthMm)
        {
            correctionMm += RoomOffsetShortLineDeltaMm;
        }

        return baseOffsetMm + correctionMm;
    }


}
