using System.Globalization;

namespace AutoDimensionModule.Core;

internal enum DimStep
{
    Contour = 1,
    Perim = 2,
    Faces = 3,
    Finish = 4,
    Weight = 5,
    Offset = 6,
    RoomMerge = 7,
    Extend = 8,
    SmallRoom = 9,
    CrossMerge = 10,
    DupRef = 11,
    Dimensions = 12,
    Text = 13,
    Analysis = 14,
    CornerJoin = 17,
    Planning = 18,
    Creation = 19,
}

internal enum StageGroup
{
    Fixed,
    Preparation,
    Room,
    Plan,
}

internal sealed record StageInfo(DimStep Step, string Title, StageGroup Group, string Description, bool JournalOnly = false);

internal sealed record ThresholdInfo(string Name, string Label, string Unit, DimStep[] Steps, string Hint)
{
    public string Summary { get; init; } = Hint;
    public double Min { get; init; }
    public double Max { get; init; } = double.PositiveInfinity;
    public bool Integer { get; init; }

    public double LegacyMax { get; init; } = double.NaN;

    public bool TryParse(string text, out double value)
    {
        string normalized = text.Trim().Replace(',', '.');
        bool parsed = double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        return parsed && IsValidValue(value);
    }

    public bool TryLoad(string text, out double value)
    {
        if (TryParse(text, out value))
        {
            return true;
        }

        string normalized = text.Trim().Replace(',', '.');
        bool parsed = double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        if (parsed && value > Max && value <= LegacyMax)
        {
            value = Max;
            return true;
        }

        return false;
    }

    public bool IsValidValue(double value)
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

    public static readonly StageInfo[] Stages =
    [
        new(DimStep.Contour, "Контур здания", StageGroup.Fixed,
            "Наружная грань периметра. В вершине квадрат пробника собирает стены и колонны в размер."),
        new(DimStep.Perim, "Линия периметра", StageGroup.Fixed,
            "Размерная линия периметра со смещением наружу."),
        new(DimStep.Faces, "Кэш граней стен", StageGroup.Preparation,
            "До помещений читает боковые и solid-грани всех стен снимка вида в общий кэш. Выполняется всегда; галочка выполнения заблокирована включённой. При отладке пишет только журнал; диагностические линии не рисуются.", JournalOnly: true),
        new(DimStep.Finish, "Границы помещений", StageGroup.Fixed,
            "Для каждого помещения отдельно, по его контуру: чистовая граница и привязка ElementId. Периметр и другие помещения в проход не входят. Галочка видимости — слой этапа; категория «Помещения» — отдельная галочка в окне."),
        new(DimStep.Weight, "Отсев по весу", StageGroup.Room,
            "Для каждого помещения отдельно, по его линиям. Короче порога своего веса снимается, равная остаётся. Диагональ — вдвое длиннее. Invisible — всегда. Периметр и линии других помещений в список не попадают."),
        new(DimStep.Offset, "Сдвиг внутрь помещения", StageGroup.Room,
            "Для каждого помещения отдельно, внутрь по его линиям: база по стороне и одна ступень, если площадь и зазор до стены оба выше порога. Сложная форма получает дополнительную поправку при площади выше 1-й ступени и зазоре не меньше её порога. Короче порога линия — сдвиг меньше на поправку. Периметр и линии других помещений шаг не читает."),
        new(DimStep.RoomMerge, "Склейка линий помещения", StageGroup.Room,
            "Для каждого помещения отдельно, только его линии: нормали в одну сторону, перекрытие, стык или зазор между торцами до допуска коллинеарности — одна линия. Ось — крайняя по нормали сдвига, дальше от границы помещения. Вес — меньший приоритет. Периметр и линии других помещений в пару не входят."),
        new(DimStep.Extend, "Дотягивание концов", StageGroup.Room,
            "Для каждого помещения отдельно, только его линии, до прохода пар. Периметр и линии других помещений в список не попадают. Конец тянется к стене впереди, иначе к оси Grid. Нет цели — стоит. Пересекаемые перпендикулярные стены не тоньше порога — в Id. Счёт и плотность пишутся сразу."),
        new(DimStep.SmallRoom, "Пары малого помещения", StageGroup.Room,
            "Для комнаты отдельно, после дотягивания концов. До «пара до»: проход пар (совпадающие концы, |Δperp| ≤ «Δperp: малое помещение») — лучшая на оси проигравшей; ≤ «площадь до» ещё убирает параллельные Id; при близких счетах сравниваются длина и TraceId. Затем склейка торцами: вдоль до «зазор склейки вдоль оси», поперёк тот же Δperp (встречные нормали — вдвое меньше). Выше «пара до» — у линий Insulation снимаются Id утеплителя, вес и счёт пересчитываются."),
        new(DimStep.CrossMerge, "Склейка по всему плану", StageGroup.Plan,
            "Коллинеарные пары, продолжение, вложение и слияние в одной очереди. Поперечный допуск общий по весам; общая комната или обе линии без комнат дают добавку. Все пары проходят одинаковый поперечный допуск и минимумы счёта. Коэффициент коллинеарности Collinearity поощряет близкие оси: 1 при поперечном расстоянии до 50 мм включительно, 0 от 500 мм, между ними линейно; продольный зазор не больше 300 мм. Первыми идут линии с большей изопериметрической площадью (средняя по помещениям, нет помещений — 0), при равной площади — менее плотные. Для пары проверяются дальняя, средняя и ближняя оси; если все три не проходят проверку стен, пробуется дополнительный сдвиг. После проверки минимумов счёта охват добавляет ReachShare: до 1 балла за 5 и более доступных соседей. Положение оси и сосед выбираются по полному счёту с ReachShare. При равенстве (|Δ| ≤ 1e-9) осей сохраняется первая в порядке дальняя → средняя → ближняя, соседей — меньший TraceId."),
        new(DimStep.DupRef, "Отбор дублей линий", StageGroup.Fixed,
            "Сравниваются параллельные линии с перекрытием вдоль больше 3 мм и расстоянием поперёк до 3000 мм включительно. После подбора граней: при одинаковых наборах остаётся линия с большим DimLineScore; при точном равенстве — обе. Покрытая частями нескольких оставшихся линий удаляется, только если у каждой покрывающей линии строго больше граней. Grid не участвует в сравнении и подсчёте граней, но остаётся в размерах. Грани пересекаемых элементов защищены. Отбор работает без отладки; отладка показывает полные дубли исходного снимка, включая удаляемые линии."),
        new(DimStep.Dimensions, "Общие грани", StageGroup.Fixed,
            "Общие грани соседей до 3000 мм: пересечение, защита Insulation по числу помещений, внутренняя вместо крайней, приоритет веса, затем место для текста. Пустые линии удаляются, снятые концы укорачиваются с хвостом 100 мм. Отладка рисует изменённые оставшиеся линии на 14 DIM References (Warning/Error — всегда). Категория «Размеры» — отдельный флажок в Settings."),
        new(DimStep.Text, "Результат раскладки", StageGroup.Fixed,
            "Голубые рамки текста в фактических позициях после применения раскладки."),
        new(DimStep.Analysis, "Анализ раскладки", StageGroup.Fixed,
            "Плотность адаптированных рамок текста, дубли привязок, фактические ряды и пересечения по правилам солвера. Отладка рисует оранжевый прогноз раскладки до применения и полосу запаса склейки 11 на 17 DIM Analysis; фактические рамки показывает только этап 16. Видимость включается отдельно. Размеры не меняет."),
        new(DimStep.CornerJoin, "Сшивка углов", StageGroup.Room,
            "Для каждого помещения отдельно, сразу после границ и до отсева по весу: близкие торцы непараллельных линий сходятся в пересечение осей. Угол и зазор задаются порогами. Invisible пропускается. Торец сшивается один раз; перенос с переворотом или длиной меньше минимума веса отменяется. Периметр и линии других помещений в пару не входят."),
        new(DimStep.Planning, "Размещение размерных линий", StageGroup.Fixed,
            "После отбора дублей и до создания размеров подбирает положение линий, чтобы уменьшить наложения текста. Проверяет переносы одной линии и пары соседей, сохраняя исходные измерения и ограничения стен. Без улучшения оставляет исходное положение. По умолчанию выключен. Отладка рисует изменённые линии и пишет причины переносов и отказов."),
        new(DimStep.Creation, "Создание размеров", StageGroup.Fixed,
            "Размеры по граням и ElementId линии: NewDimension по цепочкам, плотные первыми; вынос концов, повтор со ссылкой оси при отказе, запасной набор leave-one-out. Затем раскладка текста: расчёт положений, Apply, чтение позиций. Отладка пишет журнал создания и подробности раскладки; Warning/Error — всегда. Диагностических линий нет.", JournalOnly: true),
    ];

    private static readonly Dictionary<DimStep, StageInfo> _byStep = Stages.ToDictionary(static stage => stage.Step);

    public static readonly DimStep[] PreparationSteps = GetStepsInGroup(StageGroup.Preparation);

    public static readonly DimStep[] RoomSteps = GetStepsInGroup(StageGroup.Room);

    public static readonly DimStep[] PlanSteps = GetStepsInGroup(StageGroup.Plan);

    public static StageInfo GetStage(DimStep step) => _byStep[step];

    public static string GetStageNumber(DimStep step) => (step switch
    {
        DimStep.CornerJoin => 5,
        DimStep.Weight => 6,
        DimStep.Offset => 7,
        DimStep.RoomMerge => 8,
        DimStep.Extend => 9,
        DimStep.SmallRoom => 10,
        DimStep.CrossMerge => 11,
        DimStep.DupRef => 12,
        DimStep.Planning => 13,
        DimStep.Dimensions => 14,
        DimStep.Creation => 15,
        DimStep.Text => 16,
        DimStep.Analysis => 17,
        _ => (int)step,
    }).ToString("00");

    public static bool IsMovable(DimStep step) => _byStep.TryGetValue(step, out StageInfo? stage) && stage.Group != StageGroup.Fixed;

    public static bool IsRoomStep(DimStep step) => _byStep.TryGetValue(step, out StageInfo? stage) && stage.Group == StageGroup.Room;

    internal static bool IsJournalOnly(DimStep step) => GetStage(step).JournalOnly;

    public static string GetStageTitle(DimStep step) => GetStage(step).Title;

    public static string GetStageLogTitle(DimStep step) => step switch
    {
        DimStep.Contour => "contour",
        DimStep.Perim => "perimeter",
        DimStep.Faces => "faces",
        DimStep.Finish => "room bounds",
        DimStep.Weight => "weight filter",
        DimStep.Offset => "room offset",
        DimStep.RoomMerge => "room merge",
        DimStep.Extend => "end extend",
        DimStep.SmallRoom => "small room",
        DimStep.CrossMerge => "cross merge",
        DimStep.DupRef => "duplicates",
        DimStep.Planning => "placement",
        DimStep.Dimensions => "dimensions",
        DimStep.Creation => "create dimensions",
        DimStep.Text => "text layout",
        DimStep.Analysis => "analysis",
        DimStep.CornerJoin => "corner join",
        _ => step.ToString(),
    };

    public static string GetStageDescription(DimStep step) => GetStage(step).Description;

    private static DimStep[] GetStepsInGroup(StageGroup group) => [.. Stages.Where(stage => stage.Group == group).OrderBy(stage => GetStageNumber(stage.Step)).Select(static stage => stage.Step)];

    public static readonly ThresholdInfo[] Items =
    [
        new(nameof(DimensionThresholds.PerimeterGridMarginMm), "Запас сетки за периметром", Mm, [DimStep.Contour], "Поле flood-fill сетки за габаритом здания."),
        new(nameof(DimensionThresholds.PerimeterGridCellMm), "Ячейка flood-fill сетки", Mm, [DimStep.Contour], "Меньше — точнее контур, но дольше заливка.") { Min = 10 },
        new(nameof(DimensionThresholds.PerimeterMinFacadeLengthMm), "Мин. длина фасадного участка", Mm, [DimStep.Contour], "Короче порога участок не считается фасадом."),
        new(nameof(DimensionThresholds.PerimeterFacadeMaxWythes), "Слоёв фасадного пакета", Count, [DimStep.Contour], "Обшивка, утеплитель и конструкция, включая наружную кожу flood.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PerimeterBearingWallMinMm), "Толщина несущей стены", Mm, [DimStep.Contour], "Стена не тоньше порога — несущая: утеплитель берётся только снаружи от неё, слои и стены внутри здания периметр не берёт.") { Summary = "Стена этой толщины или толще считается несущей; утеплитель учитывается только снаружи." },
        new(nameof(DimensionThresholds.PerimeterContourGuideMinWidthMm), "Мин. толщина стены контура", Mm, [DimStep.Contour], "Контур — наружная грань самой крайней наружу стены не тоньше порога. Тоньше (обшивка) грань не задаёт и выравнивается по стене.") { Summary = "Минимальная толщина стены, чья наружная грань задаёт контур здания." },
        new(nameof(DimensionThresholds.PerimeterContourGuideMinLengthMm), "Мин. длина крайней стены контура", Mm, [DimStep.Contour], "Крайняя наружу стена задаёт грань, если не короче порога. Все короче — грань самой длинной."),
        new(nameof(DimensionThresholds.ContourCollinearPerpMm), "Допуск коллинеарности", Mm, [DimStep.Contour, DimStep.RoomMerge], "Поперечное смещение, при котором участки считаются одной осью. Контур — коллинеарные стороны. Склейка в помещение — |Δperp| в целых мм и зазор между торцами, ровно порог берётся, ось — крайняя по нормали сдвига, вес порог не меняет.") { Summary = "Допуск смещения участков от общей оси; в помещении также ограничивает зазор между торцами." },
        new(nameof(DimensionThresholds.CollinearGapMm), "Зазор склейки вдоль оси", Mm, [DimStep.Contour, DimStep.SmallRoom, DimStep.CrossMerge], "Допустимый зазор вдоль оси. Перекрытие (зазор < 0) склеивается, вес не влияет. Вложение при склейке: выступ торца короткой за длинную — тот же допуск. На 10: склейка торцами и совпадение концов пары — каждый конец в пределах допуска.") { Summary = "Максимальный зазор вдоль оси, при котором линии можно склеить." },
        new(nameof(DimensionThresholds.ReachToWallMaxMm), "Макс. дотяг до стены", Mm, [DimStep.Contour, DimStep.Extend], "Дальше порога линия до стены не тянется. Контур — луч до соседнего участка. Дотягивание концов — до оси стены. Ровно порог берётся.") { Summary = "Максимальное расстояние, на которое конец линии тянется к стене." },
        new(nameof(DimensionThresholds.ContourFacadeExtendMaxMm), "Макс. удлинение фасада", Mm, [DimStep.Contour], "Предел дотяга фасадного участка при сшивке."),
        new(nameof(DimensionThresholds.ContourMinTurnSin), "Мин. синус поворота", Share, [DimStep.Contour], "Меньший поворот контура считается прямым продолжением.") { Max = 1 },
        new(nameof(DimensionThresholds.ContourParallelStubMaxDeg), "Макс. угол короткого участка", Deg, [DimStep.Contour], "Короткий параллельный участок с меньшим углом схлопывается.") { Max = 45 },
        new(nameof(DimensionThresholds.ColumnAxisMinAspectRatio), "Мин. вытянутость колонны", Times, [DimStep.Contour], "Отношение сторон, с которого у колонны есть ось.") { Min = 1 },
        new(nameof(DimensionThresholds.InsulationByWidthMaxMm), "Утеплитель: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "Вес стены: ≤ порога и не составная → Insulation. Толще порога, если слой не задал вес: пустой параметр или «кладка» → Brickwork, «бетон» → Auxiliary.") { Summary = "Несоставная стена не толще этого значения считается утеплителем." },
        new(nameof(DimensionThresholds.InsulationLayersByWidthMaxMm), "Утеплитель из прослоек: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и ровно один слой-прослойка → Insulation."),
        new(nameof(DimensionThresholds.BrickworkByWidthMaxMm), "Кладка: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и слоёв ≥ 2 → Brickwork."),

        new(nameof(DimensionThresholds.PerimeterOffsetMm), "Смещение размерной линии периметра", Mm, [DimStep.Perim, DimStep.Dimensions], "Отступ наружу на шаге Периметр."),

        new(nameof(DimensionThresholds.ElementSearchMm), "Дальность поиска элемента", Mm, [DimStep.Finish, DimStep.Dimensions], "На этом расстоянии от точки или линии ищутся стена и колонна. Размер — ширина полосы вокруг линии. Раскладка текста — шаг пробы ближайшего помещения вдоль, если центр сегмента вне помещений.") { Min = 1, Summary = "Расстояние поиска стен, колонн и ближайшего помещения вокруг точки или линии." },
        new(nameof(DimensionThresholds.RoomSquareMm), "Квадрат поиска: помещения", Mm, [DimStep.Finish, DimStep.CornerJoin, DimStep.Extend], "Сторона квадрата пробы стены и колонны: середины частей границы, все углы на этапе сшивки и дотягивание концов.") { Min = 1 },
        new(nameof(DimensionThresholds.PerimeterSquareMm), "Квадрат поиска: периметр", Mm, [DimStep.Contour, DimStep.Dimensions], "Сторона квадрата пробы стены и колонны для периметрального контура: Id угла.") { Min = 1 },
        new(nameof(DimensionThresholds.IfcLoopGapMm), "Разрыв IFC-петли", Mm, [DimStep.Finish], "Больше порога — вставить ребро; меньше — коллинеарные на середину зазора."),
        new(nameof(DimensionThresholds.IfcLoopCollinearPerpMm), "Коллинеарность рёбер IFC", Mm, [DimStep.Finish], "Max |Δperp| соседних рёбер, чтобы считать их коллинеарными."),
        new(nameof(DimensionThresholds.FinishCollinearMergeMm), "Склейка коллинеарных хорд", Mm, [DimStep.Finish], "Хорды одного помещения склеиваются, если |Δperp| и зазор вдоль не больше порога."),
        new(nameof(DimensionThresholds.RoomInteriorStepMm), "Шаг поиска точки внутри", Mm, [DimStep.Finish], "Шаг, с которым ищется точка внутри помещения.") { Min = 1 },
        new(nameof(DimensionThresholds.RoomPolygonProbeMm), "Отступ тестовой точки", Mm, [DimStep.Finish], "Смещение тестовой точки от границы помещения."),

        new(nameof(DimensionThresholds.InsulationMinLengthMm), "Ось: Insulation", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.RoomHoleMinLengthMm), "Ось: RoomHole", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.BrickworkMinLengthMm), "Ось: Brickwork", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),
        new(nameof(DimensionThresholds.AuxiliaryMinLengthMm), "Ось: Auxiliary", Mm, [DimStep.Weight], "±X / ±Y. Короче порога снимается, равная остаётся. Диагональ — вдвое длиннее."),

        new(nameof(DimensionThresholds.RoomOffsetBaseRightOrBelowMm), "Сдвиг внутрь помещения: правая / нижняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "База вдоль нормали внутрь комнаты."),
        new(nameof(DimensionThresholds.RoomOffsetBaseLeftOrAboveMm), "Сдвиг внутрь помещения: левая / верхняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "База вдоль нормали внутрь комнаты."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAreaM2), "Сдвиг внутрь помещения: площадь 1-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAreaM2), "Сдвиг внутрь помещения: площадь 2-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetLargeAreaM2), "Сдвиг внутрь помещения: площадь 3-й ступени от", M2, [DimStep.Offset], "Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAxisGapMm), "Сдвиг внутрь помещения: зазор до оси 1-й ступени от", Mm, [DimStep.Offset], "Зазор до оси стены, снятый до сдвига. Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetSmallAxisGapCorrectionMm), "Сдвиг внутрь помещения: поправка 1-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAxisGapMm), "Сдвиг внутрь помещения: зазор до оси 2-й ступени от", Mm, [DimStep.Offset], "Зазор до оси стены, снятый до сдвига. Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetMediumAxisGapCorrectionMm), "Сдвиг внутрь помещения: поправка 2-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetLargeAxisGapMm), "Сдвиг внутрь помещения: зазор до оси 3-й ступени от", Mm, [DimStep.Offset], "Зазор до оси стены, снятый до сдвига. Ровно порог в ступень не входит."),
        new(nameof(DimensionThresholds.RoomOffsetLargeAxisGapCorrectionMm), "Сдвиг внутрь помещения: поправка 3-й ступени", Mm, [DimStep.Offset], "Старшая ступень её заменяет."),
        new(nameof(DimensionThresholds.RoomOffsetShortLineMm), "Сдвиг внутрь помещения: линия короче", Mm, [DimStep.Offset], "Линия короче порога — сдвиг оси меньше на поправку. Ровно порог поправки не даёт."),
        new(nameof(DimensionThresholds.RoomOffsetShortLineCorrectionMm), "Сдвиг внутрь помещения: поправка короткой линии", Mm, [DimStep.Offset], "Вычитается из сдвига оси, если линия короче порога."),
        new(nameof(DimensionThresholds.RoomOffsetShapeComplexityMin), "Сложная форма: непрямоугольность от", Share, [DimStep.Offset], "1 − площадь контуров / площадь минимального охватывающего прямоугольника. 0 — прямоугольник. Ровно порог получает поправку.") { Max = 1, Summary = "Насколько форма комнаты должна отличаться от прямоугольника для дополнительного сдвига." },
        new(nameof(DimensionThresholds.RoomOffsetShapeCorrectionMm), "Сложная форма: дополнительный сдвиг", Mm, [DimStep.Offset], "При непрямоугольности не ниже порога, изопериметрической площади выше 1-й ступени и зазоре не меньше её порога. Складывается с остальными поправками. Стены нет — без поправки.") { Summary = "Дополнительный сдвиг для сложной формы при достаточной площади комнаты и зазоре до стены." },
        new(nameof(DimensionThresholds.WallAxisMinWidthMm), "Мин. толщина стены зазора и сбора Id", Mm, [DimStep.Offset, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Extend], "Стены не толще порога игнорируются на всех этапах: цели, зазор до оси, сбор Id, периметр, грани размера. Витраж входит в зазор, только если виден на виде.") { Summary = "Стены этой толщины и тоньше не учитываются при построении размеров." },
        new(nameof(DimensionThresholds.AlongProbeStepMm), "Шаг проб вдоль линии", Mm, [DimStep.Finish, DimStep.Offset, DimStep.CrossMerge, DimStep.Dimensions], "Линия делится на равные части около этой длины. Границы помещений — квадрат в середине каждой части. Зазор до оси — пробы на стыках; пока частей не больше двух — середина. Зазор для счёта — середины тех же частей. Раскладка текста — даль пробы помещения вдоль: MaxAlongProbeMultiples × порог (не ниже шага ElementSearchMm).") { Min = 10, Summary = "Расстояние между пробами вдоль линии при поиске границ, стен и места для текста." },

        new(nameof(DimensionThresholds.RoomCornerStitchMaxGapMm), "Сшивание угла: зазор торцов до", Mm, [DimStep.CornerJoin], "Торцы двух линий под углом сшивания не дальше порога сходятся в пересечение осей. Ровно порог берётся."),
        new(nameof(DimensionThresholds.RoomCornerStitchMinDeg), "Сшивание угла: угол от", Deg, [DimStep.CornerJoin], "Меньший угол между осями не меньше порога.") { Min = 1, Max = 90 },
        new(nameof(DimensionThresholds.RoomCornerStitchMaxDeg), "Сшивание угла: угол до", Deg, [DimStep.CornerJoin], "Меньший угол между осями не больше порога. Значение от 90° разрешает прямые углы.") { Max = 180 },

        new(nameof(DimensionThresholds.SmallRoomWinnerMaxAreaM2), "Малое помещение: площадь до", M2, [DimStep.SmallRoom], "До этого порога включительно — полный проход пар: победитель, ось на проигравшем, из Id убираются параллельные стены."),
        new(nameof(DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2), "Малое помещение: пара до", M2, [DimStep.SmallRoom], "До этого порога включительно — проход пар и склейка торцами. Выше «площадь до» — без чистки Id. Выше «пара до» — у линий Insulation снимаются Id утеплителя, вес и счёт пересчитываются.") { Summary = "Предельная площадь комнаты для прохода пар и склейки торцами." },
        new(nameof(DimensionThresholds.SmallRoomCollinearPerpMm), "Δperp: малое помещение", Mm, [DimStep.SmallRoom], "Макс. |Δperp| для прохода пар и склейки торцами на 10. Ровно порог берётся. Попутные нормали сдвига — порог, встречные — половина порога.") { Summary = "Поперечный допуск пар в комнате; для встречных направлений сдвига — вдвое меньше." },

        new(nameof(DimensionThresholds.InsulationMergePerpMm), "Δperp: утеплитель", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом утеплителя. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.RoomHoleMergePerpMm), "Δperp: отверстие", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом отверстия. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.BrickworkMergePerpMm), "Δperp: кладка", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом кладки. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.AuxiliaryMergePerpMm), "Δperp: вспомогательная", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом вспомогательной. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.SameRoomMergePerpExtraMm), "Δperp: общая комната или обе без комнат", Mm, [DimStep.CrossMerge], "Добавка к общему допуску, если у пары есть общая комната или обе линии без помещений. Встречные нормали делят сумму на 2; для коллинеарной пары полученный допуск дополнительно делится на 2.") { Summary = "Добавка к поперечному допуску для общей комнаты или двух линий без комнат." },
        new(nameof(DimensionThresholds.MergeWallAxisMinMm), "Склейка: мин. до оси стены", Mm, [DimStep.CrossMerge], "Сдвигаемая линия и параллельная стена вдоль её прежнего отрезка. Обе на месте — не проверяется. От стены — можно (но не ближе жёсткого пола). К стене: граница — ближайший прежний зазор пары с той же стороны больше 0 (линия на месте тоже), но не больше порога: уже ближе порога — новая ось не ближе этого зазора, иначе не ближе порога. Линия на оси стены порог не ослабляет. Через ось стены сдвинутой линией — полный порог. Ровно порог и ровно прежний зазор берутся. Длина стены, сторона, своя она или чужая — не важны.") { Summary = "Минимальный зазор до параллельной стены при сдвиге к ней; уже тесный зазор нельзя уменьшать." },
        new(nameof(DimensionThresholds.MergeWallAxisHardMinMm), "Склейка: пол нового отступа до оси стены", Mm, [DimStep.CrossMerge], "Новый отступ склейки не ближе порога к оси параллельной стены, перекрывающей вдоль хоть одну линию пары. Если линия уже стояла ближе с той же стороны стены, допускается сохранить или увеличить ближайший прежний положительный зазор пары. При переходе через ось стены это исключение не действует. Ровно граница берётся. Если задан выше «мин. до оси стены» — действует он с тем же исключением прежнего зазора. Линии пары, коллинеарные в пределах 50 мм, пол не проверяют.") { Summary = "Минимальный новый отступ до оси стены; прежний меньший зазор можно сохранить или увеличить." },
        new(nameof(DimensionThresholds.WallBetweenMaxMm), "Стена между: перекрытие вдоль", Mm, [DimStep.CrossMerge], "На 11 пара получает штраф WallBetween = −1, если параллельные стены строго между исходными осями вместе перекрывают хотя бы одну линию вдоль больше порога. Перекрытия считаются без повторов, в целых мм; ровно порог и меньше — WallBetween = 0; если строго между осями нет ни одной параллельной стены — бонус WallBetween = +1. Оценка учитывается один раз, до минимумов счёта; сама по себе пару не запрещает. На 08/10 этого запрета и оценки нет.") { Summary = "Порог перекрытия стенами между линиями: выше него счёт пары −1; без стен между линиями +1." },
        new(nameof(DimensionThresholds.OwnWallMaxMm), "Макс. от своей оси", Mm, [DimStep.RoomMerge, DimStep.SmallRoom, DimStep.CrossMerge], "Свои стены — стены, чей Id записан на линии. Ось дальше порога от хоть одной своей параллельной стены любой линии пары — пару не берём. Нормали сдвига не важны. На 08 и 11 это новая ось склейки; на 10 — ось проигравшей (пара) и новая ось склейки торцами. Своих таких стен нет — пару берём. У склеек при поперечном зазоре до 50 мм проверка пропускается; у прохода пар 10 — нет.") { Summary = "Максимальное расстояние новой оси до любой своей параллельной стены." },
        new(nameof(DimensionThresholds.CriticalDensityStepMm), "Критический шаг плотности", Mm, [DimStep.CrossMerge, DimStep.Dimensions], $"Линия плотная, если у n размеров подряд (n от 1 до {DimensionReferenceDensity.MaxDimensionsInRow}) средняя длина короче n × порог: один короче порога, два подряд в среднем — 2 × порог и так далее (150, 100, 150 — среднее 133 < 150, плотная); ровно n × порог (три по 150 мм) — не плотная. Длинный размер входит в ряд и поднимает среднее. Длина линии не важна. Размеры плотных рядов — тесные. Склейки плотностью не режутся: коэффициент плотности DimLineScore: −1 — критическая линия (тесные есть), 0 — шаг меньше 2 × порог, иначе 1. У всех пар счёт ограничивает «Мин. счёт склейки». Очередь склейки — большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0), при равной площади — менее плотные. Порядок создания размеров — плотные первыми.") { Min = 1, Summary = "Базовый порог тесноты размеров: для ряда из нескольких размеров порог растёт с их количеством." },
        new(nameof(DimensionThresholds.MergeMinScore), "Мин. счёт склейки", Points, [DimStep.CrossMerge], "Все пары этапа 11. Сумма DimLineScore готовой линии (g o a c d k Proportion Length TextMargin минус crowd) и DimPairScore исходной пары (Rooms Overlap Shift Proximity Collinearity Common WallBetween). Ряды текста DensityRows — только журнал, в сумму не входят. Сначала DimLineScore проходит «Мин. счёт линии», DimPairScore — «Мин. счёт пары», результат — «Мин. счёт результата». Общая сумма меньше порога — отказ score с коэффициентами, ровно порог проходит. После минимумов ReachShare добавляет до 1 балла при выборе оси и соседа; будущие продолжения счёт повторно не проверяют.") { Max = 17, LegacyMax = 18, Summary = "Минимальная сумма счёта линии, исходной пары и результата, при которой разрешена склейка." },
        new(nameof(DimensionThresholds.MergePreferredNormalMinDepthMm), "Глубина нормали вверх/влево", Mm, [DimStep.CrossMerge], "Встречные нормали: от средней оси меряется средняя глубина до стен в обе стороны. Если вверх (+Y) или влево (−X) глубже порога — нормаль туда; иначе — в сторону большей средней глубины, при равенстве — нормаль рамы. Ровно порог приоритета не даёт.") { Summary = "Средняя глубина, с которой нормаль встречной склейки идёт вверх/влево." },
        new(nameof(DimensionThresholds.PairWallBufferMinMm), "Запас за текстом: запасной предел", Mm, [DimStep.CrossMerge], "Действует, только если «Предел запаса за текстом» не больше этого значения: тогда глубина участка ограничивается высотой текста плюс этот порог. Коэффициент TextMargin — абсолютный запас перед подписями линии: запас не больше этого порога — −1.") { Summary = "Предел глубины за текстом, если основной предел задан не больше него; запас не больше него — TextMargin −1." },
        new(nameof(DimensionThresholds.PairWallBufferMaxMm), "Предел запаса за текстом", Mm, [DimStep.CrossMerge], "Глубина каждого участка перед текстом ограничивается высотой его текста плюс этот порог: запасы не меньше порога считаются равными. Коэффициент TextMargin — абсолютный запас перед подписями линии: не меньше этого порога или без препятствий — 1, между порогами линейно. Проверяется сторона сдвига (+ShiftNormal) в полосах текста и промежутках между ними; пустые концы за крайними подписями и стены позади оси запас не ограничивают.") { Summary = "Запас за текстом сверх этого значения склейку не улучшает." },
        new(nameof(DimensionThresholds.PairOwnWallBestGapMm), "Свои стены: полный бонус до оси", Mm, [DimStep.CrossMerge], "Расстояние от окончательной оси склейки до самой дальней своей параллельной стены по BoundaryElementIds: до этого порога OwnWall = 1. Своих параллельных стен нет — OwnWall = 0.") { Summary = "Расстояние до самой дальней своей параллельной стены, в пределах которого действует полный бонус." },
        new(nameof(DimensionThresholds.PairOwnWallPenaltyGapMm), "Свои стены: полный штраф до оси", Mm, [DimStep.CrossMerge], "От этого расстояния до самой дальней своей параллельной стены OwnWall = −1; между порогами — линейно от 1 до −1. Если порог не больше порога бонуса, OwnWall сразу меняется с 1 на −1 при превышении порога бонуса.") { Summary = "Расстояние до самой дальней своей параллельной стены, начиная с которого действует полный штраф." },

        new(nameof(DimensionThresholds.ReachMinWidthMm), "Стена-цель не тоньше", Mm, [DimStep.Extend], "Ровно порог берётся. Цель дотягивания на конце и стены в квадрате цели."),
        new(nameof(DimensionThresholds.ReachMaxMm), "Макс. до оси Grid", Mm, [DimStep.Extend], "Дальше ось не берётся. Каждый конец дотягивается независимо. Если пересекающая линию Grid ближе оси впереди, берётся её Id без удлинения. При равной дальности конец идёт к оси впереди.") { Summary = "Максимальное расстояние, на которое конец линии тянется к оси Grid." },
        new(nameof(DimensionThresholds.ReachPastWallMm), "За ось стены", Mm, [DimStep.Extend], "Конец заходит за ось взятой стены на эту величину."),

        new(nameof(DimensionThresholds.MergeLineMinScore), "Мин. счёт линии", Points, [DimStep.CrossMerge], "Все пары этапа 11: полный DimLineScore линии (g o a c d k Proportion Length TextMargin минус crowd, до 9) должен быть не меньше порога; ровно порог проходит. Высокий счёт пары его не компенсирует. Отказ в логе — line-score с коэффициентами.") { Min = 2, Max = 9, Summary = "Минимальный счёт готовой линии для склейки; высокий счёт пары его не компенсирует." },
        new(nameof(DimensionThresholds.MergePairMinScore), "Мин. счёт пары", Points, [DimStep.CrossMerge], "DimPairScore: Rooms Overlap Shift Proximity Collinearity Common WallBetween Unique, до 8. Common = max(доля общих граней, W/(W+1)), W — сумма (число живых параллельных линий с общей опорой − 1); один элемент у двух линий даёт 0,5, у пяти — 0,8. По умолчанию минимум 5. Проверяется отдельно от линии и результата; ровно порог проходит. Отказ — pair-score.") { Min = 0, Max = 8, LegacyMax = 13, Summary = "Минимальный счёт исходной пары без компенсации результатом." },
        new(nameof(DimensionThresholds.MergeResultMinScore), "Мин. счёт результата", Points, [DimStep.CrossMerge], "Сумма трёх коэффициентов готовой линии: Proportion Length TextMargin, до 3. По умолчанию 1,5 — половина числа коэффициентов. DensityRows в сумму не входит. TextMargin — абсолютный запас перед подписями: обычно 1. Проверяется отдельно от линии и пары; ровно порог проходит. Отказ — merge-score.") { Min = 0, Max = 3, Summary = "Минимальный счёт результата без компенсации линией и парой." },
        new(nameof(DimensionThresholds.DimLineScoreTieShare), "Ничья по счёту", Share, [DimStep.SmallRoom], "На 10 разность сумм DimLineScore меньше порога — сравниваем длину, затем TraceId. На 12 одинаковые наборы граней сравниваются по точному общему счёту; точное равенство оставляет обе линии.") { Max = 1, Summary = "Разница счетов, ниже которой победителя в комнате выбирают по длине линии." },
        new(nameof(DimensionThresholds.SimilarLineLengthMm), "Похожие линии: Δдлины", Mm, [DimStep.DupRef], "Максимальная разница длин пары для выбора победителя. Ровно порог берётся.") { Min = 0 },
        new(nameof(DimensionThresholds.SimilarLineEndMm), "Похожие линии: Δконца", Mm, [DimStep.DupRef], "Максимальная разница начал и концов вдоль общей оси. Ровно порог берётся.") { Min = 0 },
        new(nameof(DimensionThresholds.SimilarLineSharedShare), "Похожие линии: доля общих граней", Share, [DimStep.DupRef], "Минимальная доля общих уникальных граней каждой линии. Grid не считается; пустые наборы пару не дают.") { Max = 1 },

        new(nameof(DimensionThresholds.DimensionLineOverhangMm), "Вынос размерной линии", Mm, [DimStep.Creation], "Каждый конец удлиняется перед созданием размера."),
        new(nameof(DimensionThresholds.PlanAxisRows), "Рядов сдвига линии", Count, [DimStep.Planning], "При включённом плане размещения ось цепочки пробуется на 1…N шагов ряда от своей стены.") { Min = 0, Integer = true },
        new(nameof(DimensionThresholds.PlanMaxPasses), "Проходов поиска", Count, [DimStep.Planning], "Проходов одиночных и парных ходов на группу; проход без улучшения останавливает поиск.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PlanMaxGroup), "Макс. линий в группе", Count, [DimStep.Planning], "Бо́льшая группа делится на куски по порогу; соседи вне куска не двигаются.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PlanMaxSimulations), "Пробных раскладок на вид", Count, [DimStep.Planning], "Общий бюджет раскладок текста на поиск; исчерпан — сохраняется лучший найденный план.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.CrossesToleranceMm), "Допуск выхода за пересекаемую грань", Mm, [DimStep.Planning], "Ось может уйти за край элемента, грань которого она пересекала, не дальше порога; дальше ход отвергается (crosses).") { Min = 0 },
        new(nameof(DimensionThresholds.NearbyParallelFaceMm), "Близкие параллельные грани", Mm, [DimStep.Dimensions], "Грани ближе порога — остаётся одна по приоритету. Ось Grid в том же зазоре снимается, если рядом стена."),
        new(nameof(DimensionThresholds.ParallelWallAxisMaxMm), "Макс. от оси параллельной стены", Mm, [DimStep.Perim, DimStep.Dimensions], "Поперечный отступ периметра дальше порога от оси параллельной стены не делается. Грань размера дальше порога от линии не берётся. Склейку ограничивают попутные и встречные пороги.") { Summary = "Максимальный поперечный отступ от оси параллельной стены для периметра и граней размера." },

        new(nameof(DimensionThresholds.TextLineMinNeighborLengthMm), "Текст на линии: мин. длина соседа", Mm, [DimStep.Text], "Одиночный короткий между длинными ищет на линии только при соседе не короче порога и только к большему соседу. Иначе — сразу ряды.") { Summary = "Минимальная длина соседа, при которой текст короткого сегмента сначала ищет место на линии." },
    ];
}
