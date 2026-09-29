using System.Globalization;

namespace AutoDimensionModule.Core;

// Номер шага = номер слоя «NN DIM …» и кнопки ленты; при перестановке номер остаётся за шагом.
internal enum DimStep
{
    Contour = 1,
    Perim = 2,
    Finish = 3,
    Weight = 4,
    RoomMerge = 5,
    Offset = 6,
    Extend = 7,
    CrossMerge = 8,
    Opposite = 9,
    Nested = 10,
    Dimensions = 14,
    Text = 15,
}

/// <summary>Параметр окна настроек: свойство <see cref="DimensionThresholds"/> и шаги, на которые оно влияет.</summary>
internal sealed record ThresholdInfo(string Name, string Label, string Unit, DimStep[] Steps, string Hint)
{
    public double Min { get; init; }
    public double Max { get; init; } = double.PositiveInfinity;
    public bool Integer { get; init; }

    // Запятая и точка — оба разделителя: в русской раскладке вводят запятую.
    public bool TryParse(string text, out double value)
    {
        string normalized = text.Trim().Replace(',', '.');
        bool parsed = double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        return parsed && Accepts(value);
    }

    public bool Accepts(double value)
    {
        bool whole = !Integer || value == Math.Floor(value);
        return !double.IsNaN(value) && !double.IsInfinity(value) && value >= Min && value <= Max && whole;
    }

    public static string Format(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}

internal static class DimensionSettingsCatalog
{
    private const string Mm = "мм";
    private const string M2 = "м²";
    private const string Deg = "°";
    private const string Times = "×";
    private const string Share = "доля";
    private const string Count = "шт";

    // Шаги, которые можно выключить и переставить. Остальные — опорные: только параметры.
    public static readonly DimStep[] RoomSteps = [DimStep.Weight, DimStep.RoomMerge, DimStep.Offset];

    public static readonly DimStep[] PlanSteps =
    [
        DimStep.Extend,
        DimStep.CrossMerge,
        DimStep.Opposite,
    ];

    public static bool IsMovable(DimStep step) => Array.IndexOf(RoomSteps, step) >= 0 || Array.IndexOf(PlanSteps, step) >= 0;

    public static bool IsRoomStep(DimStep step) => Array.IndexOf(RoomSteps, step) >= 0;

    // Подпись в Settings и в документации. Подкатегория линии остаётся английской: «05 DIM RoomMerge».
    public static string Title(DimStep step)
        => step switch
        {
            DimStep.Contour => "Контур",
            DimStep.Perim => "Периметр",
            DimStep.Finish => "Отделка",
            DimStep.Weight => "Отсев",
            DimStep.RoomMerge => "Склейка",
            DimStep.Offset => "Сдвиг",
            DimStep.Extend => "Дотяг",
            DimStep.CrossMerge => "Слияние",
            DimStep.Opposite => "Встречные",
            DimStep.Nested => "Вложенные",
            DimStep.Dimensions => "Размеры",
            DimStep.Text => "Эталон",
            _ => step.ToString(),
        };

    public static string Description(DimStep step)
        => step switch
        {
            DimStep.Contour => "Наружная грань периметра: flood-fill сетка, фасадный пакет, замыкание углов. В вершине квадрат пробника ElementId: в размер входят все стены и колонны, которые он пересекает.",
            DimStep.Perim => "Размерная линия периметра со смещением наружу.",
            DimStep.Finish => "Чистовая граница помещения из IFC-петель и привязка ElementId.",
            DimStep.Weight => "До склейки, внутри комнаты, длина ещё отделка. Короче порога снимается, равная остаётся. Ось: Insulation не снимается, RoomHole 150 мм, Brickwork 300 мм, Auxiliary 500 мм. Диагональ на 500 мм длиннее. Invisible снимается всегда. Периметр — на том же снимке.",
            DimStep.RoomMerge => "Параллельные линии одной комнаты: зазор вдоль и |Δperp| не больше зазора склейки — одна линия. Ось — середина. Вес — приоритетный из двух, RoomHole его не повышает, Id — уникальный список обеих. Invisible не входит.",
            DimStep.Offset => "Сдвиг линии внутрь помещения по изопериметрической площади.",
            DimStep.Extend => "Дотяг концов линии до оси стены или оси Grid после сдвига. Периметр — на том же снимке.",
            DimStep.CrossMerge => "Сначала склейка разрывов комнат и периметра: зазор вдоль — зазор склейки, вес не влияет, Δperp по весу (Insulation 3000, RoomHole 1500, Brickwork 1000, Auxiliary 500 мм; разный вес — среднее; одно помещение — ×2); нормали в одну сторону; вес склейки — приоритетный, RoomHole его не повышает, Id — уникальный список обеих; ось — самая дальняя по нормали и не ближе половины штатного отступа; пара склеивается, только если зазор до стены новой оси не меньше 500 мм. Невидимые не входят. Числа — в параметрах этого шага.",
            DimStep.Opposite => "Встречные, которые продолжают прямую и ближе 150 мм поперёк, склеиваются в одну ось — самую дальнюю по нормали, если зазор до стены новой оси не меньше 500 мм. Остальные встречные ближе Max Δperp: победитель — среднее четырёх параметров, ниже порога ничья.",
            DimStep.Nested => "Перед размерами, после привязки Id, один проход. Короткую линию той же стороны поглощает самая длинная, которая её покрывает: выступ торцов и Δperp вложенной. Ось — самая дальняя по нормали; вложенная, чей сдвиг перескакивает стену (при сдвиге оси — ещё и ближе 500 мм к ней), остаётся отдельной. Невидимые не входят. Комнаты и периметр — вместе.",
            DimStep.Dimensions => "Создание размеров: вынос, поиск граней и ElementId.",
            DimStep.Text => "Зелёный контур эталона в исходном положении текста, до сдвига раскладки.",
            _ => string.Empty,
        };

    public static readonly ThresholdInfo[] Items =
    [
        // 01 Contour
        new(nameof(DimensionThresholds.PerimeterGridMarginMm), "Запас сетки за периметром", Mm, [DimStep.Contour], "Поле flood-fill сетки за габаритом здания."),
        new(nameof(DimensionThresholds.PerimeterGridCellMm), "Ячейка flood-fill сетки", Mm, [DimStep.Contour], "Меньше — точнее контур, но дольше заливка.") { Min = 10 },
        new(nameof(DimensionThresholds.PerimeterMinFacadeLengthMm), "Мин. длина фасадного участка", Mm, [DimStep.Contour], "Короче порога участок не считается фасадом."),
        new(nameof(DimensionThresholds.PerimeterFacadeMaxWythes), "Слоёв фасадного пакета", Count, [DimStep.Contour], "Обшивка, утеплитель и конструкция, включая наружную кожу flood.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PerimeterContourGuideMinWidthMm), "Мин. толщина стены контура", Mm, [DimStep.Contour], "Контур — наружная грань самой крайней наружу стены не тоньше порога. Тоньше (обшивка) грань не задаёт и выравнивается по стене."),
        new(nameof(DimensionThresholds.PerimeterContourGuideMinLengthMm), "Мин. длина крайней стены контура", Mm, [DimStep.Contour], "Крайняя наружу стена задаёт грань, если не короче порога. Все короче — грань самой длинной."),
        new(nameof(DimensionThresholds.ContourCollinearPerpMm), "Допуск коллинеарности контура", Mm, [DimStep.Contour], "Поперечное смещение, при котором участки контура считаются коллинеарными."),
        new(nameof(DimensionThresholds.CollinearGapMm), "Зазор склейки вдоль оси", Mm, [DimStep.Contour, DimStep.RoomMerge, DimStep.CrossMerge, DimStep.Opposite], "Допустимый зазор вдоль оси. Перекрытие (зазор < 0) склеивается. На склейке внутри комнаты тот же порог и для |Δperp|. На слиянии вес не влияет. RoomHole на встречных — ×3."),
        new(nameof(DimensionThresholds.ContourRayMaxExtensionMm), "Макс. удлинение луча", Mm, [DimStep.Contour], "Насколько контур может дотянуться лучом до соседнего участка."),
        new(nameof(DimensionThresholds.ContourFacadeExtendMaxMm), "Макс. удлинение фасада", Mm, [DimStep.Contour], "Предел дотяга фасадного участка при сшивке."),
        new(nameof(DimensionThresholds.ContourMinTurnSin), "Мин. синус поворота", Share, [DimStep.Contour], "Меньший поворот контура считается прямым продолжением.") { Max = 1 },
        new(nameof(DimensionThresholds.ContourParallelToleranceDeg), "Допуск параллельности", Deg, [DimStep.Contour], "Угол, при котором участки контура считаются параллельными.") { Max = 45 },
        new(nameof(DimensionThresholds.ContourParallelStubMaxDeg), "Макс. угол короткого участка", Deg, [DimStep.Contour], "Короткий параллельный участок с меньшим углом схлопывается.") { Max = 45 },
        new(nameof(DimensionThresholds.ColumnAxisMinAspectRatio), "Мин. вытянутость колонны", Times, [DimStep.Contour], "Отношение сторон, с которого у колонны есть ось.") { Min = 1 },
        new(nameof(DimensionThresholds.InsulationByWidthMaxMm), "Утеплитель: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "Вес стены: ≤ порога и не составная → Insulation. Толще порога, если слой не задал вес: пустой параметр или «кладка» → Brickwork, «бетон» → Auxiliary."),
        new(nameof(DimensionThresholds.InsulationLayersByWidthMaxMm), "Утеплитель из прослоек: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и ровно один слой-прослойка → Insulation."),
        new(nameof(DimensionThresholds.BrickworkByWidthMaxMm), "Кладка: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и слоёв ≥ 2 → Brickwork."),

        // 02 Perim
        new(nameof(DimensionThresholds.PerimeterOffsetMm), "Смещение размерной линии периметра", Mm, [DimStep.Perim, DimStep.Dimensions], "Отступ размерной линии наружу от периметра."),

        // 03 Finish
        new(nameof(DimensionThresholds.BoundaryIdPlanProbeSizeMm), "Пробник ElementId", Mm, [DimStep.Contour, DimStep.Finish], "Сторона квадрата на секущей. Середина части хорды — ближайшая стена или колонна. Угол контура — все, чей габарит пересекает квадрат.") { Min = 1 },
        new(nameof(DimensionThresholds.FinishProbeStepMm), "Шаг пробника вдоль грани", Mm, [DimStep.Finish], "Длинная грань делится на равные части около этой длины. Квадрат — в середине каждой части.") { Min = 1 },
        new(nameof(DimensionThresholds.IfcLoopGapMm), "Разрыв IFC-петли", Mm, [DimStep.Finish], "Больше порога — вставить ребро; меньше — коллинеарные на середину зазора."),
        new(nameof(DimensionThresholds.IfcLoopCollinearPerpMm), "Коллинеарность рёбер IFC", Mm, [DimStep.Finish], "Max |Δperp| соседних рёбер, чтобы считать их коллинеарными."),
        new(nameof(DimensionThresholds.RoomInteriorStepMm), "Шаг поиска точки внутри", Mm, [DimStep.Finish], "Шаг пробы стороны помещения.") { Min = 1 },
        new(nameof(DimensionThresholds.RoomPolygonProbeMm), "Отступ тестовой точки", Mm, [DimStep.Finish], "Смещение тестовой точки от границы помещения."),

        // 04 Weight. Склейка 05 — тот же CollinearGapMm, что у контура.
        new(nameof(DimensionThresholds.RoomHoleMinLengthMm), "Ось: RoomHole", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ длиннее на добавку."),
        new(nameof(DimensionThresholds.BrickworkMinLengthMm), "Ось: Brickwork", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ длиннее на добавку."),
        new(nameof(DimensionThresholds.AuxiliaryMinLengthMm), "Ось: Auxiliary", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ длиннее на добавку."),
        new(nameof(DimensionThresholds.DiagonalMinLengthMm), "Диагональ: добавка", Mm, [DimStep.Weight], "Прибавляется к порогу оси. Короче суммы снимается, равная остаётся. Invisible снимается всегда."),

        // 06 Offset
        new(nameof(DimensionThresholds.RoomOffsetBaseRightOrBelowMm), "Сдвиг: правая / нижняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "Базовый сдвиг внутрь помещения."),
        new(nameof(DimensionThresholds.RoomOffsetBaseLeftOrAboveMm), "Сдвиг: левая / верхняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "Базовый сдвиг внутрь помещения."),
        new(nameof(DimensionThresholds.RoomOffsetDeltaMm), "Сдвиг: поправка малой / средней", Mm, [DimStep.Offset, DimStep.CrossMerge], "−поправка для малой комнаты, +поправка для средней."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAreaM2), "Сдвиг: малая комната до", M2, [DimStep.Offset, DimStep.CrossMerge], "Изопериметрическая площадь, ниже которой сдвиг уменьшается."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAreaM2), "Сдвиг: средняя комната от", M2, [DimStep.Offset, DimStep.CrossMerge], "Выше порога сдвиг растёт на поправку."),
        new(nameof(DimensionThresholds.RoomOffsetWideGapMm), "Сдвиг: зазор от", Mm, [DimStep.Offset], "Выше порога к сдвигу добавляется поправка зазора."),
        new(nameof(DimensionThresholds.RoomOffsetWideGapCorrectionMm), "Сдвиг: поправка зазора", Mm, [DimStep.Offset], "Добавка при зазоре выше порога «зазор от» и не выше дальнего."),
        new(nameof(DimensionThresholds.RoomOffsetFarGapMm), "Сдвиг: дальний зазор от", Mm, [DimStep.Offset], "Выше порога действует поправка дальнего зазора."),
        new(nameof(DimensionThresholds.RoomOffsetFarGapCorrectionMm), "Сдвиг: поправка дальнего зазора", Mm, [DimStep.Offset], "Добавка при зазоре выше порога дальнего зазора."),
        new(nameof(DimensionThresholds.WallReachMinWidthMm), "Стены-цели: толщина больше", Mm, [DimStep.Offset, DimStep.Extend, DimStep.CrossMerge, DimStep.Opposite, DimStep.Nested], "Стены в целях отверстия и зазора до стены. Ровно порог не берётся. Витраж входит в зазор, только если виден на виде."),
        new(nameof(DimensionThresholds.WallGapSampleStepMm), "Шаг проб зазора до стены", Mm, [DimStep.Offset, DimStep.CrossMerge, DimStep.Opposite, DimStep.Nested], "Линия делится на равные части около этой длины. Пробы на стыках; пока частей не больше двух — середина.") { Min = 10 },

        // 07 Extend
        new(nameof(DimensionThresholds.InsulationReachMinWidthMm), "Цель Insulation: стена толще", Mm, [DimStep.Extend], "Ближайшая стена толще порога."),
        new(nameof(DimensionThresholds.BrickworkReachMinWidthMm), "Цель Brickwork: стена толще", Mm, [DimStep.Extend], "Ближайшая стена толще порога."),
        new(nameof(DimensionThresholds.AuxiliaryReachMinWidthMm), "Цель Auxiliary: стена толще", Mm, [DimStep.Extend], "Ближайшая стена толще порога."),
        new(nameof(DimensionThresholds.RoomHoleReachMinWidthMm), "Цель RoomHole: стена толще", Mm, [DimStep.Extend], "Конец встаёт на ось ближайшей стены толще порога."),
        new(nameof(DimensionThresholds.InsulationReachLengthFactor), "Insulation: макс. до стены или оси", Times, [DimStep.Extend], "Не дальше этой доли длины линии. Дальше — удлинение свободного конца."),
        new(nameof(DimensionThresholds.RoomHoleReachLengthFactor), "RoomHole: макс. до стены или оси", Times, [DimStep.Extend], "Доля длины линии. Ось Grid в этом пределе побеждает даже ближнюю стену."),
        new(nameof(DimensionThresholds.BrickworkReachLengthFactor), "Brickwork: макс. до стены или оси", Times, [DimStep.Extend], "Не дальше этой доли длины линии. Дальше — удлинение свободного конца."),
        new(nameof(DimensionThresholds.AuxiliaryReachLengthFactor), "Auxiliary: макс. до стены или оси", Times, [DimStep.Extend], "Не дальше этой доли длины линии. Дальше — удлинение свободного конца."),
        new(nameof(DimensionThresholds.InsulationReachPastCenterMm), "Insulation: за ось стены", Mm, [DimStep.Extend], "Стена в пределе — конец проходит её ось ещё на эту величину."),
        new(nameof(DimensionThresholds.BrickworkReachPastCenterMm), "Brickwork: за ось стены", Mm, [DimStep.Extend], "Стена в пределе — конец проходит её ось ещё на эту величину."),
        new(nameof(DimensionThresholds.AuxiliaryReachPastCenterMm), "Auxiliary: за ось стены", Mm, [DimStep.Extend], "Стена в пределе — конец проходит её ось ещё на эту величину."),
        new(nameof(DimensionThresholds.ExtendOpenEndMm), "Удлинение свободного конца", Mm, [DimStep.Extend], "Нет цели в пределе — конец на эту величину. Ось Grid в пределе — ещё эта величина за осью."),

        // 08 CrossMerge. Склейка внутри комнаты — один CollinearGapMm; здесь Δperp по весу.
        new(nameof(DimensionThresholds.InsulationMergePerpMm), "Δperp: утеплитель", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом утеплителя. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.RoomHoleMergePerpMm), "Δperp: отверстие", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом отверстия. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.BrickworkMergePerpMm), "Δperp: кладка", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом кладки. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.AuxiliaryMergePerpMm), "Δperp: вспомогательная", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом вспомогательной. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.SameRoomMergePerpExtraMm), "Δperp: одно помещение", Mm, [DimStep.CrossMerge], "Добавка к поперечному допуску, если у пары есть общее помещение."),
        new(nameof(DimensionThresholds.MergeMinWallGapMm), "Min зазор до стены склейки", Mm, [DimStep.CrossMerge, DimStep.Opposite, DimStep.Nested], "Слияние — склейка разрыва, Встречные — продолжение прямой, Вложенные — поглощение со сдвигом оси: пара склеивается, только если зазор до стены новой линии не меньше порога."),

        // 09 Opposite, 10 Nested
        new(nameof(DimensionThresholds.DimLineScoreTieShare), "Ничья по среднему", Share, [DimStep.Opposite], "Среднее четырёх параметров. Меньше порога — остаются обе.") { Max = 1 },
        new(nameof(DimensionThresholds.OppositePairMaxPerpMm), "Max Δperp встречной пары", Mm, [DimStep.Opposite], "Общая стена и покрывающая: встречные линии дальше порога поперёк оси в пару не идут."),
        new(nameof(DimensionThresholds.OppositeCollinearPerpMm), "Δperp продолжения встречных", Mm, [DimStep.Opposite], "Встречные, которые продолжают прямую: ближе порога поперёк оси склеиваются в одну линию, самую дальнюю по нормали."),
        new(nameof(DimensionThresholds.FilterLengthToleranceMm), "Допуск длины", Mm, [DimStep.Opposite, DimStep.Nested], "Встречные — выступ линии внутри встречной покрывающей. Вложенные — выступ торцов вложенной."),
        new(nameof(DimensionThresholds.FilterPairMaxPerpMm), "Max Δperp пары", Mm, [DimStep.Opposite, DimStep.Nested], "Встречные — пара отверстий из разных комнат. Вложенные — зазор вложенной той же стороны."),

        // 14 Dimensions
        new(nameof(DimensionThresholds.DimensionLineOverhangMm), "Вынос размерной линии", Mm, [DimStep.Dimensions], "Каждый конец удлиняется перед созданием размера."),
        new(nameof(DimensionThresholds.DimensionIdOutlineMm), "Полоса поиска Id", Mm, [DimStep.Contour, DimStep.Dimensions], "Outline вокруг размерной линии для колонн и стен."),
        new(nameof(DimensionThresholds.NearbyParallelFaceMm), "Близкие параллельные грани", Mm, [DimStep.Dimensions], "Грани ближе порога — остаётся одна по приоритету."),
        new(nameof(DimensionThresholds.FaceOffsetReachFactor), "Дальность грани", Times, [DimStep.Dimensions], "Поперечная дальность грани = множитель × смещение периметра."),
    ];
}
