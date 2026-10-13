using System.Globalization;

namespace AutoDimensionModule.Core;

// Номер шага = номер слоя «NN DIM …» и кнопки ленты; при перестановке номер остаётся за шагом.
internal enum DimStep
{
    Contour = 1,
    Perim = 2,
    Finish = 3,
    Weight = 4,
    Offset = 5,
    RoomMerge = 6,
    SmallRoom = 7,
    Faces = 8,
    LongMerge = 9,
    CrossMerge = 10,
    Extend = 11,
    Winner = 12,
    DupRef = 13,
    Dimensions = 14,
    Text = 15,
    Analysis = 16,
}

internal enum StageGroup
{
    // Опорный: не выключается и не переставляется.
    Fixed,
    Room,
    Plan,
}

// JournalOnly: этап не меняет линии, видимость слоя всегда выключена.
internal sealed record StageInfo(DimStep Step, string Title, StageGroup Group, string Description, bool JournalOnly = false);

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
    private const string Points = "балл";

    // Один этап — одна строка: подпись в Settings и логе, группа, текст подсказки. Порядок строк — порядок по умолчанию в группе.
    // Подкатегория линии остаётся английской: «06 DIM RoomMerge» (DimLineStyles). Тест: StagesCoverEveryStepInEnumOrder.
    public static readonly StageInfo[] Stages =
    [
        new(DimStep.Contour, "Контур", StageGroup.Fixed,
            "Наружная грань периметра. В вершине квадрат пробника собирает стены и колонны в размер."),
        new(DimStep.Perim, "Периметр", StageGroup.Fixed,
            "Размерная линия периметра со смещением наружу."),
        new(DimStep.Finish, "Границы помещений", StageGroup.Fixed,
            "Для каждого помещения отдельно, по его контуру: чистовая граница и привязка ElementId. Периметр и другие помещения в проход не входят. Галочка видимости — слой этапа; категория «Помещения» — отдельная галочка в окне."),
        new(DimStep.Weight, "Отсев линий по весу", StageGroup.Room,
            "Для каждого помещения отдельно, по его линиям. Короче порога своего веса снимается, равная остаётся. Диагональ — вдвое длиннее. Invisible — всегда. Периметр и линии других помещений в список не попадают."),
        new(DimStep.Offset, "Сдвиг в помещение", StageGroup.Room,
            "Для каждого помещения отдельно, внутрь по его линиям: база по стороне и одна ступень, если площадь и зазор до стены оба выше порога. Короче порога линия — сдвиг меньше на поправку. Периметр и линии других помещений шаг не читает."),
        new(DimStep.RoomMerge, "Склейка в помещение", StageGroup.Room,
            "Для каждого помещения отдельно, только его линии: нормали в одну сторону, перекрытие, стык или зазор между торцами до допуска коллинеарности — одна линия. Ось — крайняя по нормали сдвига, дальше от границы помещения. Вес — меньший приоритет. Периметр и линии других помещений в пару не входят."),
        new(DimStep.SmallRoom, "Проход пар в помещении", StageGroup.Room,
            "Для комнаты отдельно, до дотягивания концов. До «пара до»: проход пар (совпадающие концы, |Δperp| ≤ «Δperp: малое помещение») — лучшая на оси проигравшей; ≤ «площадь до» ещё убирает параллельные Id; ничья — обе остаются. Затем склейка торцами: вдоль до «зазор склейки вдоль оси», поперёк тот же Δperp (встречные нормали — вдвое меньше). Выше «пара до» — ничего."),
        new(DimStep.Faces, "Грани стен", StageGroup.Plan,
            "Боковые и solid-грани всех стен вида читаются один раз в кэш. Линии не меняет. При отладке рисует все дошедшие до этапа линии помещений и периметра, независимо от предыдущих снимков."),
        new(DimStep.LongMerge, "Коллинеарная склейка", StageGroup.Plan,
            "Свой жадный проход, отдельно от комбинированной склейки. Только коллинеарные, длина не режет. Поперёк — свой допуск, в одну сторону нормалей — шире. Сосед — с большим охватом, затем счёт; большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0), при равной площади — менее плотные. Поперечный сдвиг — дальняя ось, если нормали в одну сторону, иначе середина. Стены — как у комбинированной склейки. Плотность не режет."),
        new(DimStep.CrossMerge, "Комбинированная склейка", StageGroup.Plan,
            "Продолжение, вложение и слияние одним проходом. Сосед — с большим охватом, затем счёт; большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0), при равной площади — менее плотные; склейка отбрасывается, если её общий счёт меньше «Мин. счёт склейки». Поперечный сдвиг — дальняя ось, если нормали в одну сторону, иначе середина."),
        new(DimStep.Extend, "Дотягивание концов", StageGroup.Plan,
            "Линии помещений, каждая сама по себе, после коллинеарной и комбинированной склейки. Конец тянется к стене впереди, иначе к оси Grid. Нет цели — стоит. Пересекаемые перпендикулярные стены не тоньше порога — в Id. Счёт и плотность пишутся сразу. Периметр не тянется."),
        new(DimStep.Winner, "Выбор победителя", StageGroup.Plan,
            "Пара вложенных линий: ось той, что останется, рядом со своими стенами обеих линий. Ось не двигается. Такая пара: лучшая по счёту снимает другую и забирает её помещения и Id. Далёкая своя стена — пары нет, обе остаются. Ничья — обе остаются. Счёт и плотность пишутся сразу."),
        new(DimStep.DupRef, "Дубли граней", StageGroup.Fixed,
            "Перед созданием размеров удаляет линию, все грани которой покрыты частями нескольких оставшихся линий. При одинаковых наборах граней остаётся линия с большим общим DimLineScore; при равенстве остаются обе. Удаление не зависит от отладки. Отладка показывает полные дубли, включая удаляемые линии, и пишет причины удаления."),
        new(DimStep.Dimensions, "Размеры", StageGroup.Fixed,
            "Размеры по граням и ElementId линии. При отладке этапа в логе — секция «Размеры» и подробная раскладка текста (Warning/Error раскладки — всегда)."),
        new(DimStep.Text, "Эталон", StageGroup.Fixed,
            "Зелёный контур выбранного эталона там, куда установлен текст."),
        new(DimStep.Analysis, "Анализ", StageGroup.Fixed,
            "Плотность текста, дубли привязок, пересечения и запас рядов. Линии и размеры не меняет."),
    ];

    private static readonly Dictionary<DimStep, StageInfo> _byStep = Stages.ToDictionary(static stage => stage.Step);

    // Шаги, которые можно выключить и переставить. Остальные — опорные: только параметры.
    public static readonly DimStep[] RoomSteps = Of(StageGroup.Room);

    public static readonly DimStep[] PlanSteps = Of(StageGroup.Plan);

    public static StageInfo Stage(DimStep step) => _byStep[step];

    // Число из XML (Enum.TryParse берёт «17») — не этап таблицы: не переставляется, ReadSteps его пропускает.
    public static bool IsMovable(DimStep step) => _byStep.TryGetValue(step, out StageInfo? stage) && stage.Group != StageGroup.Fixed;

    public static bool IsRoomStep(DimStep step) => _byStep.TryGetValue(step, out StageInfo? stage) && stage.Group == StageGroup.Room;

    internal static bool IsJournalOnly(DimStep step) => Stage(step).JournalOnly;

    public static string Title(DimStep step) => Stage(step).Title;

    public static string Description(DimStep step) => Stage(step).Description;

    private static DimStep[] Of(StageGroup group) => [.. Stages.Where(stage => stage.Group == group).Select(static stage => stage.Step)];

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
        new(nameof(DimensionThresholds.ContourCollinearPerpMm), "Допуск коллинеарности", Mm, [DimStep.Contour, DimStep.RoomMerge], "Поперечное смещение, при котором участки считаются одной осью. Контур — коллинеарные стороны. Склейка в помещение — |Δperp| в целых мм и зазор между торцами, ровно порог берётся, ось — крайняя по нормали сдвига, вес порог не меняет."),
        new(nameof(DimensionThresholds.CollinearGapMm), "Зазор склейки вдоль оси", Mm, [DimStep.Contour, DimStep.SmallRoom, DimStep.LongMerge, DimStep.CrossMerge, DimStep.Winner], "Допустимый зазор вдоль оси. Перекрытие (зазор < 0) склеивается, вес не влияет. Вложение и выбор победителя: выступ торца короткой за длинную — тот же допуск. На 07: склейка торцами и совпадение концов пары — каждый конец в пределах допуска."),
        new(nameof(DimensionThresholds.ReachToWallMaxMm), "Макс. дотяг до стены", Mm, [DimStep.Contour, DimStep.Extend], "Дальше порога линия до стены не тянется. Контур — луч до соседнего участка. Дотягивание концов — до оси стены. Ровно порог берётся."),
        new(nameof(DimensionThresholds.ContourFacadeExtendMaxMm), "Макс. удлинение фасада", Mm, [DimStep.Contour], "Предел дотяга фасадного участка при сшивке."),
        new(nameof(DimensionThresholds.ContourMinTurnSin), "Мин. синус поворота", Share, [DimStep.Contour], "Меньший поворот контура считается прямым продолжением.") { Max = 1 },
        new(nameof(DimensionThresholds.ContourParallelStubMaxDeg), "Макс. угол короткого участка", Deg, [DimStep.Contour], "Короткий параллельный участок с меньшим углом схлопывается.") { Max = 45 },
        new(nameof(DimensionThresholds.ColumnAxisMinAspectRatio), "Мин. вытянутость колонны", Times, [DimStep.Contour], "Отношение сторон, с которого у колонны есть ось.") { Min = 1 },
        new(nameof(DimensionThresholds.InsulationByWidthMaxMm), "Утеплитель: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "Вес стены: ≤ порога и не составная → Insulation. Толще порога, если слой не задал вес: пустой параметр или «кладка» → Brickwork, «бетон» → Auxiliary."),
        new(nameof(DimensionThresholds.InsulationLayersByWidthMaxMm), "Утеплитель из прослоек: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и ровно один слой-прослойка → Insulation."),
        new(nameof(DimensionThresholds.BrickworkByWidthMaxMm), "Кладка: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и слоёв ≥ 2 → Brickwork."),

        // 02 Perim
        new(nameof(DimensionThresholds.PerimeterOffsetMm), "Смещение размерной линии периметра", Mm, [DimStep.Perim, DimStep.Dimensions], "Отступ наружу на шаге Периметр."),

        // 03 Finish
        new(nameof(DimensionThresholds.ElementSearchMm), "Дальность поиска элемента", Mm, [DimStep.Contour, DimStep.Finish, DimStep.Extend, DimStep.Dimensions], "На этом расстоянии от точки или линии ищутся стена и колонна. Границы помещений, угол контура и дотягивание концов — сторона квадрата. Размер — ширина полосы вокруг линии. Раскладка текста — шаг пробы ближайшего помещения вдоль, если центр сегмента вне помещений.") { Min = 1 },
        new(nameof(DimensionThresholds.IfcLoopGapMm), "Разрыв IFC-петли", Mm, [DimStep.Finish], "Больше порога — вставить ребро; меньше — коллинеарные на середину зазора."),
        new(nameof(DimensionThresholds.IfcLoopCollinearPerpMm), "Коллинеарность рёбер IFC", Mm, [DimStep.Finish], "Max |Δperp| соседних рёбер, чтобы считать их коллинеарными."),
        new(nameof(DimensionThresholds.RoomInteriorStepMm), "Шаг поиска точки внутри", Mm, [DimStep.Finish], "Шаг, с которым ищется точка внутри помещения.") { Min = 1 },
        new(nameof(DimensionThresholds.RoomPolygonProbeMm), "Отступ тестовой точки", Mm, [DimStep.Finish], "Смещение тестовой точки от границы помещения."),

        // 04 Weight
        new(nameof(DimensionThresholds.InsulationMinLengthMm), "Ось: Insulation", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.RoomHoleMinLengthMm), "Ось: RoomHole", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.BrickworkMinLengthMm), "Ось: Brickwork", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.AuxiliaryMinLengthMm), "Ось: Auxiliary", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),

        // 05 Offset
        new(nameof(DimensionThresholds.RoomOffsetBaseRightOrBelowMm), "Сдвиг в помещение: правая / нижняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "База вдоль нормали внутрь комнаты."),
        new(nameof(DimensionThresholds.RoomOffsetBaseLeftOrAboveMm), "Сдвиг в помещение: левая / верхняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "База вдоль нормали внутрь комнаты."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAreaM2), "Сдвиг в помещение: площадь 1-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAreaM2), "Сдвиг в помещение: площадь 2-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetLargeAreaM2), "Сдвиг в помещение: площадь 3-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAxisGapMm), "Сдвиг в помещение: зазор до оси 1-й ступени от", Mm, [DimStep.Offset], "Зазор до оси стены, снятый до сдвига. Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAxisGapCorrectionMm), "Сдвиг в помещение: поправка 1-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAxisGapMm), "Сдвиг в помещение: зазор до оси 2-й ступени от", Mm, [DimStep.Offset], "Зазор до оси стены, снятый до сдвига. Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAxisGapCorrectionMm), "Сдвиг в помещение: поправка 2-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetLargeAxisGapMm), "Сдвиг в помещение: зазор до оси 3-й ступени от", Mm, [DimStep.Offset], "Зазор до оси стены, снятый до сдвига. Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetLargeAxisGapCorrectionMm), "Сдвиг в помещение: поправка 3-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetShortLineMm), "Сдвиг в помещение: линия короче", Mm, [DimStep.Offset], "Линия короче порога — сдвиг оси меньше на поправку. Ровно порог поправки не даёт."),
        new(nameof(DimensionThresholds.RoomOffsetShortLineCorrectionMm), "Сдвиг в помещение: поправка короткой линии", Mm, [DimStep.Offset], "Вычитается из сдвига оси, если линия короче порога."),
        new(nameof(DimensionThresholds.WallAxisMinWidthMm), "Мин. толщина стены зазора и сбора Id", Mm, [DimStep.Offset, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Extend, DimStep.Winner], "Для целей отверстия и зазора до оси — строго больше порога. Для пересекающих линию перпендикулярных стен в Id — не меньше порога. Витраж входит в зазор, только если виден на виде."),
        new(nameof(DimensionThresholds.AlongProbeStepMm), "Шаг проб вдоль линии", Mm, [DimStep.Finish, DimStep.Offset, DimStep.CrossMerge, DimStep.Winner, DimStep.Dimensions], "Линия делится на равные части около этой длины. Границы помещений — квадрат в середине каждой части. Зазор до оси — пробы на стыках; пока частей не больше двух — середина. Зазор для счёта — середины тех же частей. Раскладка текста — даль пробы помещения вдоль: MaxAlongProbeMultiples × порог (не ниже шага ElementSearchMm).") { Min = 10 },

        // 06. |Δperp| и зазор между торцами — ContourCollinearPerpMm.

        // 07 SmallRoom (до дотягивания концов)
        new(nameof(DimensionThresholds.SmallRoomWinnerMaxAreaM2), "Малое помещение: площадь до", M2, [DimStep.SmallRoom], "До этого порога включительно — полный проход пар: победитель, ось на проигравшем, из Id убираются параллельные стены."),
        new(nameof(DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2), "Малое помещение: пара до", M2, [DimStep.SmallRoom], "До этого порога включительно — проход пар и склейка торцами. Выше «площадь до» — без чистки Id. Выше «пара до» — у линий Insulation снимаются Id утеплителя, вес и счёт пересчитываются."),
        new(nameof(DimensionThresholds.SmallRoomCollinearPerpMm), "Δperp: малое помещение", Mm, [DimStep.SmallRoom], "Макс. |Δperp| для прохода пар и склейки торцами на 07. Ровно порог берётся. Попутные нормали сдвига — порог, встречные — половина порога."),

        // 10. Вдоль — CollinearGapMm, Δperp по весу. Друг на друга — порог вдвое.
        new(nameof(DimensionThresholds.InsulationMergePerpMm), "Δperp: утеплитель", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом утеплителя. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.RoomHoleMergePerpMm), "Δperp: отверстие", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом отверстия. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.BrickworkMergePerpMm), "Δperp: кладка", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом кладки. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.AuxiliaryMergePerpMm), "Δperp: вспомогательная", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом вспомогательной. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.SameRoomMergePerpExtraMm), "Δperp: одно помещение", Mm, [DimStep.CrossMerge], "Добавка к поперечному допуску, если у пары есть общее помещение. Нормали друг на друга — весь порог вместе с добавкой вдвое."),
        new(nameof(DimensionThresholds.MergeWallAxisMinMm), "Склейка: мин. до оси стены", Mm, [DimStep.LongMerge, DimStep.CrossMerge], "Сдвигаемая линия и параллельная стена вдоль её прежнего отрезка. Обе на месте — не проверяется. От стены — можно (но не ближе жёсткого пола). К стене: граница — ближайший прежний зазор пары с той же стороны больше 0 (линия на месте тоже), но не больше порога: уже ближе порога — новая ось не ближе этого зазора, иначе не ближе порога. Линия на оси стены порог не ослабляет. Через ось стены сдвинутой линией — полный порог. Ровно порог и ровно прежний зазор берутся. Длина стены, сторона, своя она или чужая — не важны."),
        new(nameof(DimensionThresholds.MergeWallAxisHardMinMm), "Склейка: жёсткий пол до оси стены", Mm, [DimStep.LongMerge, DimStep.CrossMerge], "Новая ось склейки не ближе порога к оси параллельной стены, перекрывающей вдоль хоть одну линию пары. Прежний зазор пары и сторона сдвига его не ослабляют: запрещены и ось на месте линии, уже стоявшей ближе, и уход от стены не дальше порога. Ровно порог берётся. Если задан выше «мин. до оси стены» — действует он. Линии пары, коллинеарные в пределах 50 мм, пол не проверяется."),
        new(nameof(DimensionThresholds.WallBetweenMaxMm), "Стена между: перекрытие вдоль", Mm, [DimStep.RoomMerge, DimStep.SmallRoom, DimStep.LongMerge, DimStep.CrossMerge], "Параллельная стена строго между осями пары блокирует склейку, только если перекрывает линию вдоль больше порога. Ровно порог и меньше — не блокирует. На 09/10 остаётся счёт b; на 06/07 мягкого штрафа нет."),
        new(nameof(DimensionThresholds.OwnWallMaxMm), "Макс. от своей оси", Mm, [DimStep.SmallRoom, DimStep.LongMerge, DimStep.CrossMerge, DimStep.Winner], "Свои стены — стены, чей Id записан на линии. Ось дальше порога от хоть одной своей параллельной стены любой линии пары — пару не берём. Нормали сдвига не важны. У склейки это новая ось, у выбора победителя — ось линии, которая останется: она стоит, и это условие пары до сравнения счёта. Своих таких стен нет — пару берём. На 07 — ось проигравшей (пара) и новая ось склейки торцами. Склейка в помещение (05) порог не читает."),
        new(nameof(DimensionThresholds.CollinearMergePerpMm), "Δperp: коллинеарная склейка", Mm, [DimStep.LongMerge], "Поперечный допуск коллинеарной склейки, когда нормали сдвига не в одну сторону. Ровно порог берётся. Вес, общее помещение и порог комбинированной склейки его не меняют."),
        new(nameof(DimensionThresholds.CollinearMergeSameShiftPerpMm), "Δperp: коллинеарная, в одну сторону", Mm, [DimStep.LongMerge], "Поперечный допуск коллинеарной склейки, когда нормали сдвига в одну сторону. Ровно порог берётся. Вес, общее помещение и порог комбинированной склейки его не меняют."),
        new(nameof(DimensionThresholds.CriticalDensityStepMm), "Критический шаг плотности", Mm, [DimStep.LongMerge, DimStep.CrossMerge, DimStep.Winner, DimStep.Dimensions], $"Линия плотная, если у n размеров подряд (n от 1 до {DimensionReferenceDensity.MaxDimensionsInRow}) средняя длина короче n × порог: один короче порога, два подряд в среднем — 2 × порог и так далее (150, 100, 150 — среднее 133 < 150, плотная); ровно n × порог (три по 150 мм) — не плотная. Длинный размер входит в ряд и поднимает среднее. Длина линии не важна. Размеры плотных рядов — тесные. Склейки плотностью не режутся: критическая линия (тесные есть) получает коэффициент плотности DimLineScore 0, иначе 1, без промежуточных значений. Счёт комбинированной склейки ограничивает «Мин. счёт склейки». Очередь склейки — большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0), при равной площади — менее плотные. Порядок создания размеров — плотные первыми.") { Min = 1 },
        new(nameof(DimensionThresholds.MergeMinScore), "Мин. счёт склейки", Points, [DimStep.CrossMerge], "Только комбинированная склейка (коллинеарная счёт не режет). Счёт склейки — DimLineScore готовой склейки (w g a c d o l) плюс DimPairScore пары (близость, помещения, стена между, нормали сдвига, совпадение веса, ряды текста, запас до стены). Меньше порога — пары нет, в логе `score <счёт><порог>` и коэффициенты `w g a c d o l p r b s e t f`. Ровно порог берётся. Охват соседей счёт не перепроверяет: соседи в нём прошли правило как пара с головой, а не как склейка с ней.") { Max = 14 },

        new(nameof(DimensionThresholds.PairWallBufferMinMm), "Нулевой запас за текстом", Mm, [DimStep.LongMerge, DimStep.CrossMerge], "Остаток до границы после высоты рядов текста: до этого зазора коэффициент f равен 0."),
        new(nameof(DimensionThresholds.PairWallBufferMaxMm), "Полный запас за текстом", Mm, [DimStep.LongMerge, DimStep.CrossMerge], "Остаток до границы после высоты рядов текста: от этого зазора коэффициент f равен 1. Между порогами — линейно. Проверяются обе стороны размерной линии."),

        // 11 Extend
        new(nameof(DimensionThresholds.ReachMinWidthMm), "Стена-цель не тоньше", Mm, [DimStep.Extend], "Ровно порог берётся. Цель дотягивания на конце и стены в квадрате цели."),
        new(nameof(DimensionThresholds.ReachMaxMm), "Макс. до оси Grid", Mm, [DimStep.Extend], "Дальше ось не берётся. Каждый конец дотягивается независимо. Если пересекающая линию Grid ближе оси впереди, берётся её Id без удлинения. При равной дальности конец идёт к оси впереди."),
        new(nameof(DimensionThresholds.ReachPastWallMm), "За ось стены", Mm, [DimStep.Extend], "Конец заходит за ось взятой стены на эту величину."),

        // 12 Winner
        new(nameof(DimensionThresholds.DimLineScoreTieShare), "Ничья по счёту", Share, [DimStep.Winner], "Разность сумм DimLineScore меньше порога — ничья, остаются обе. В логе tie.") { Max = 1 },
        new(nameof(DimensionThresholds.WinnerNestedMaxPerpMm), "Max Δperp вложенной", Mm, [DimStep.Winner], "Зазор вдоль нормали сдвига между длинной и вложенной. Нормали сдвига любые. Без общего элемента порог втрое меньше. Разный вес — порог вдвое."),

        // 14 Dimensions
        new(nameof(DimensionThresholds.DimensionLineOverhangMm), "Вынос размерной линии", Mm, [DimStep.Dimensions], "Каждый конец удлиняется перед созданием размера."),
        new(nameof(DimensionThresholds.NearbyParallelFaceMm), "Близкие параллельные грани", Mm, [DimStep.Dimensions], "Грани ближе порога — остаётся одна по приоритету. Ось Grid в том же зазоре снимается, если рядом стена."),
        new(nameof(DimensionThresholds.ParallelWallAxisMaxMm), "Макс. от оси параллельной стены", Mm, [DimStep.Perim, DimStep.Dimensions], "Поперечный отступ периметра дальше порога от оси параллельной стены не делается. Грань размера дальше порога от линии не берётся. Склейку ограничивают попутные и встречные пороги."),

        // 15 Text
        new(nameof(DimensionThresholds.TextLineMinNeighborLengthMm), "Текст на линии: мин. длина соседа", Mm, [DimStep.Text], "Одиночный короткий между длинными ищет на линии только при соседе не короче порога и только к большему соседу. Иначе — сразу ряды."),
    ];
}
