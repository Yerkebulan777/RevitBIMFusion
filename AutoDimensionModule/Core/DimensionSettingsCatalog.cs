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
    CrossMerge = 7,
    Nested = 8,
    Extend = 9,
    Continue = 10,
    Opposite = 11,
    Dimensions = 14,
    Text = 15,
    Analysis = 16,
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
        DimStep.CrossMerge,
        DimStep.Nested,
        DimStep.Extend,
        DimStep.Continue,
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
            DimStep.Extend => "Дотягивание",
            DimStep.Continue => "Продолжение",
            DimStep.CrossMerge => "Слияние",
            DimStep.Opposite => "Встречные вложенные",
            DimStep.Nested => "Попутные вложенные",
            DimStep.Dimensions => "Размеры",
            DimStep.Text => "Эталон",
            DimStep.Analysis => "Анализ",
            _ => step.ToString(),
        };

    public static string Description(DimStep step)
        => step switch
        {
            DimStep.Contour => "Наружная грань периметра: flood-fill сетка, фасадный пакет, замыкание углов. В вершине квадрат пробника ElementId: в размер входят все стены и колонны, которые он пересекает.",
            DimStep.Perim => "Размерная линия периметра со смещением наружу.",
            DimStep.Finish => "Чистовая граница помещения из IFC-петель и привязка ElementId.",
            DimStep.Weight => "До склейки, внутри комнаты, длина ещё отделка. Короче порога снимается, равная остаётся. Ось: Insulation 50 мм, RoomHole 100 мм, Brickwork 200 мм, Auxiliary 300 мм. Диагональ — вдвое длиннее. Invisible снимается всегда. Периметр — на том же снимке.",
            DimStep.RoomMerge => "Параллельные линии одной комнаты (угол до 0,1°, допуск Revit): проекции перекрываются или стыкуются, |Δperp| не больше 400 мм — одна линия. Ось — середина, направление — среднее двух углов. Вес — приоритетный из двух, RoomHole его не повышает, Id — уникальный список обеих.",
            DimStep.Offset => "Сдвиг линии внутрь вдоль нормали сдвига: база по её направлению и одна ступень, если площадь и зазор до стены оба выше порога ступени.",
            DimStep.Extend => "Каждый конец ищет цель впереди: сначала стену (ближе 1500 мм — конец на 150 мм за ось, даже если Grid ближе), потом ось Grid (не дальше 3000 мм, конец на оси). Линии хватает одной привязки: одна стена — второй конец к Grid не идёт; две стены берутся обе; без стены к Grid идёт только ближайший конец, при равной дальности — левый или нижний. Нет цели — конец стоит. Квадрат 150×150 на оси цели, не на конце линии: ElementId всего, что пересекает.",
            DimStep.CrossMerge => "Сначала склейка разрывов комнат и периметра: зазор вдоль — зазор склейки, вес не влияет, Δperp по весу (Insulation 1600, RoomHole 1100, Brickwork 850, Auxiliary 600 мм; разный вес — среднее; одно помещение — +600 мм); нормали сдвига в одну сторону; вес склейки — приоритетный, RoomHole его не повышает, Id — уникальный список обеих; ось — самая дальняя вдоль нормали сдвига; пара склеивается, только если зазор до стены новой оси не меньше 1000 мм. Числа — в параметрах этого шага.",
            DimStep.Continue => "Параллельные линии (угол до 0,1°, допуск Revit) ближе 300 мм поперёк. Нормали сдвига в одну сторону склеиваются в середину, направление итога — среднее двух углов. Затем встречные — тоже в середину, нормаль сдвига в сторону большего зазора до стены. Сдвиг каждой линии к середине стену не перескакивает. Вес не проверяется. Зазор вдоль — 500 мм.",
            DimStep.Opposite => "Параллельные, нормали сдвига друг на друга, общий BoundaryElementId. Вложенность как у попутных вложенных: длинная перекрывает короткую, выступ каждого торца не больше 500 мм, |Δperp| — зазор вложенной вдоль нормали сдвига. Короткая остаётся, если параллельные стены между ними вместе закрывают её вдоль: зазор между стенами и выступ каждого торца не больше зазора склейки (500 мм). При равной длине закрытая стеной любая из двух остаётся. Периметр входит. Победитель — среднее трёх параметров (зазор до стены, грани на метр, площадь наименьшего помещения); стены нет — 5000 мм, помещений нет — квадрат 5 м². |среднее| меньше 0,02 — ничья. Ось выжившей та же, Id снятой она забирает.",
            DimStep.Nested => "Жадное поглощение. Короткую с нормалью сдвига в ту же сторону поглощает длинная: длинная перекрывает короткую, выступ каждого торца не больше 500 мм, |Δperp| — зазор вложенной вдоль этой нормали. Итог — середина между осями, длина от крайнего торца до крайнего. Сдвиг вперёд на эту середину, который перескакивает стену, оставляет линию. Короткая остаётся, если параллельные стены между ними вместе закрывают её вдоль: зазор между стенами и выступ каждого торца не больше зазора склейки (500 мм). При равной длине закрытая стеной любая из двух остаётся. Вес не влияет. Комнаты и периметр — вместе.",
            DimStep.Dimensions => "Создание размеров: вынос, поиск граней и ElementId.",
            DimStep.Text => "Зелёный контур выбранного эталона в крайнем положении текста, куда он установлен.",
            DimStep.Analysis => "После раскладки: плотность текста, дубли привязок, пересечения и запас рядов. Линии и размеры не меняет. Секция «файл — вид» в Documents/RevitBIMFusion/AutoDimensionAnalysis.md заменяется при повторном Run.",
            _ => string.Empty,
        };

    public static readonly ThresholdInfo[] Items =
    [
        // 01 Contour
        new(nameof(DimensionThresholds.PerimeterGridMarginMm), "Запас сетки за периметром", Mm, [DimStep.Contour], "Поле flood-fill сетки за габаритом здания."),
        new(nameof(DimensionThresholds.PerimeterGridCellMm), "Ячейка flood-fill сетки", Mm, [DimStep.Contour], "Меньше — точнее контур, но дольше заливка.") { Min = 10 },
        new(nameof(DimensionThresholds.PerimeterMinFacadeLengthMm), "Мин. длина фасадного участка", Mm, [DimStep.Contour], "Короче порога участок не считается фасадом."),
        new(nameof(DimensionThresholds.PerimeterFacadeMaxWythes), "Слоёв фасадного пакета", Count, [DimStep.Contour], "Обшивка, утеплитель и конструкция, включая наружную кожу flood.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PerimeterBearingWallMinMm), "Толщина несущей стены", Mm, [DimStep.Contour], "Стена не тоньше порога — несущая: утеплитель берётся только снаружи от неё, слои и стены внутри здания периметр не берёт."),
        new(nameof(DimensionThresholds.PerimeterContourGuideMinWidthMm), "Мин. толщина стены контура", Mm, [DimStep.Contour], "Контур — наружная грань самой крайней наружу стены не тоньше порога. Тоньше (обшивка) грань не задаёт и выравнивается по стене."),
        new(nameof(DimensionThresholds.PerimeterContourGuideMinLengthMm), "Мин. длина крайней стены контура", Mm, [DimStep.Contour], "Крайняя наружу стена задаёт грань, если не короче порога. Все короче — грань самой длинной."),
        new(nameof(DimensionThresholds.ContourCollinearPerpMm), "Допуск коллинеарности контура", Mm, [DimStep.Contour], "Поперечное смещение, при котором участки контура считаются коллинеарными."),
        new(nameof(DimensionThresholds.CollinearGapMm), "Зазор склейки вдоль оси", Mm, [DimStep.Contour, DimStep.CrossMerge, DimStep.Nested, DimStep.Continue, DimStep.Opposite], "Допустимый зазор вдоль оси. Перекрытие (зазор < 0) склеивается. На слиянии и продолжении вес не влияет. На попутных и встречных вложенных длинная перекрывает короткую с тем же допуском; там же — зазор между стенами и выступ торца короткой."),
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
        new(nameof(DimensionThresholds.BoundaryIdPlanProbeSizeMm), "Пробник ElementId", Mm, [DimStep.Contour, DimStep.Finish, DimStep.Extend], "Сторона квадрата на секущей. Середина части хорды — ближайшая стена или колонна. Угол контура — все, чей габарит пересекает квадрат. Дотягивание — квадрат на оси стены или Grid, не на конце линии.") { Min = 1 },
        new(nameof(DimensionThresholds.FinishProbeStepMm), "Шаг пробника вдоль грани", Mm, [DimStep.Finish], "Длинная грань делится на равные части около этой длины. Квадрат — в середине каждой части.") { Min = 1 },
        new(nameof(DimensionThresholds.IfcLoopGapMm), "Разрыв IFC-петли", Mm, [DimStep.Finish], "Больше порога — вставить ребро; меньше — коллинеарные на середину зазора."),
        new(nameof(DimensionThresholds.IfcLoopCollinearPerpMm), "Коллинеарность рёбер IFC", Mm, [DimStep.Finish], "Max |Δperp| соседних рёбер, чтобы считать их коллинеарными."),
        new(nameof(DimensionThresholds.RoomInteriorStepMm), "Шаг поиска точки внутри", Mm, [DimStep.Finish], "Шаг, с которым ищется точка внутри помещения.") { Min = 1 },
        new(nameof(DimensionThresholds.RoomPolygonProbeMm), "Отступ тестовой точки", Mm, [DimStep.Finish], "Смещение тестовой точки от границы помещения."),

        // 04 Weight
        new(nameof(DimensionThresholds.InsulationMinLengthMm), "Ось: Insulation", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.RoomHoleMinLengthMm), "Ось: RoomHole", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.BrickworkMinLengthMm), "Ось: Brickwork", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.AuxiliaryMinLengthMm), "Ось: Auxiliary", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),

        // 05. Вдоль порога нет.
        new(nameof(DimensionThresholds.RoomMergePerpMm), "Δperp склейки", Mm, [DimStep.RoomMerge], "Параллельные одной комнаты, нормаль сдвига в одну сторону. |Δperp| — расстояние между осями вдоль этой нормали; не больше порога — одна линия, ось посередине."),

        // 06 Offset
        new(nameof(DimensionThresholds.RoomOffsetBaseRightOrBelowMm), "Сдвиг: правая / нижняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "Базовый сдвиг внутрь помещения."),
        new(nameof(DimensionThresholds.RoomOffsetBaseLeftOrAboveMm), "Сдвиг: левая / верхняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "Базовый сдвиг внутрь помещения."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAreaM2), "Сдвиг: площадь 1-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAreaM2), "Сдвиг: площадь 2-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetLargeAreaM2), "Сдвиг: площадь 3-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetWideGapMm), "Сдвиг: зазор 1-й ступени от", Mm, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetWideGapCorrectionMm), "Сдвиг: поправка 1-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetMidGapMm), "Сдвиг: зазор 2-й ступени от", Mm, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetMidGapCorrectionMm), "Сдвиг: поправка 2-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetFarGapMm), "Сдвиг: зазор 3-й ступени от", Mm, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetFarGapCorrectionMm), "Сдвиг: поправка 3-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.WallReachMinWidthMm), "Стены-цели: толщина больше", Mm, [DimStep.Offset, DimStep.CrossMerge, DimStep.Continue, DimStep.Nested], "Стены в целях отверстия и зазора до стены. Ровно порог не берётся. Витраж входит в зазор, только если виден на виде."),
        new(nameof(DimensionThresholds.WallGapSampleStepMm), "Шаг проб зазора до стены", Mm, [DimStep.Offset, DimStep.CrossMerge, DimStep.Continue, DimStep.Nested], "Линия делится на равные части около этой длины. Пробы на стыках; пока частей не больше двух — середина.") { Min = 10 },

        // 09 Extend
        new(nameof(DimensionThresholds.ReachMinWidthMm), "Стена-цель не тоньше", Mm, [DimStep.Extend], "Ровно порог берётся."),
        new(nameof(DimensionThresholds.ReachMaxMm), "Макс. до оси Grid", Mm, [DimStep.Extend], "Дальше ось не берётся. Берётся один ближайший конец. Конец останавливается на оси."),
        new(nameof(DimensionThresholds.ReachWallMaxMm), "Макс. до оси стены", Mm, [DimStep.Extend], "Дальше стена не берётся. Ровно порог берётся."),
        new(nameof(DimensionThresholds.ReachPastWallMm), "За ось стены", Mm, [DimStep.Extend], "Конец заходит за ось взятой стены на эту величину."),

        // 07. Вдоль — CollinearGapMm, Δperp по весу.
        new(nameof(DimensionThresholds.InsulationMergePerpMm), "Δperp: утеплитель", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом утеплителя. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.RoomHoleMergePerpMm), "Δperp: отверстие", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом отверстия. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.BrickworkMergePerpMm), "Δperp: кладка", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом кладки. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.AuxiliaryMergePerpMm), "Δperp: вспомогательная", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом вспомогательной. Разный вес — среднее двух порогов."),
        new(nameof(DimensionThresholds.SameRoomMergePerpExtraMm), "Δperp: одно помещение", Mm, [DimStep.CrossMerge], "Добавка к поперечному допуску, если у пары есть общее помещение."),
        new(nameof(DimensionThresholds.MergeMinWallGapMm), "Min зазор до стены склейки", Mm, [DimStep.CrossMerge], "Слияние: пара склеивается, только если зазор до стены новой линии не меньше порога."),

        // 08 Nested, 10 Continue, 11 Opposite
        new(nameof(DimensionThresholds.DimLineScoreTieShare), "Ничья по среднему", Share, [DimStep.Opposite], "Среднее трёх параметров. Меньше порога — остаются обе.") { Max = 1 },
        new(nameof(DimensionThresholds.ContinueCollinearPerpMm), "Δperp продолжения прямой", Mm, [DimStep.Continue], "Ближе порога поперёк. Нормали в одну сторону — одна ось посередине. Встречные нормали — тоже одна ось посередине."),
        new(nameof(DimensionThresholds.FilterPairMaxPerpMm), "Max Δperp вложенной", Mm, [DimStep.Nested, DimStep.Opposite], "Зазор вдоль нормали сдвига между длинной и вложенной. На встречных нормали смотрят друг на друга."),

        // 14 Dimensions
        new(nameof(DimensionThresholds.DimensionLineOverhangMm), "Вынос размерной линии", Mm, [DimStep.Dimensions], "Каждый конец удлиняется перед созданием размера."),
        new(nameof(DimensionThresholds.DimensionIdOutlineMm), "Полоса поиска Id", Mm, [DimStep.Contour, DimStep.Dimensions], "Outline вокруг размерной линии для колонн и стен."),
        new(nameof(DimensionThresholds.NearbyParallelFaceMm), "Близкие параллельные грани", Mm, [DimStep.Dimensions], "Грани ближе порога — остаётся одна по приоритету. Ось Grid в том же зазоре снимается, если рядом стена."),
        new(nameof(DimensionThresholds.FaceOffsetReachFactor), "Дальность грани", Times, [DimStep.Dimensions], "Поперечная дальность грани = множитель × смещение периметра."),
    ];
}
