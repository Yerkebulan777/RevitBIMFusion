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
    CornerJoin = 17,
    Planning = 18,
    Creation = 19,
    SharedMerge = 20,
}

internal enum StageGroup
{
    Fixed,
    Preparation,
    Room,
    Plan,
}

internal enum StageSection
{
    Perimeter,
    Rooms,
    Processing,
    Output,
}

// One description per stage: Number is the display number, LayerName the Revit line style (persisted in documents, never rename), Optional = the user can switch the stage off.
internal sealed record StageInfo(DimStep Step, int Number, string Title, string LogTitle, string LayerName, StageSection Section, StageGroup Group, string Description, bool JournalOnly = false, bool Optional = false);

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
        string normalized = text.Trim().Replace(',', '.');
        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && IsValidValue(value))
        {
            return true;
        }

        if (value > Max && value <= LegacyMax)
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
    private const string FacesPerMeter = "гр/м";

    public static readonly StageInfo[] Stages =
    [
        new(DimStep.Contour, 1, "Контур здания", "contour", DimLineStyles.Contour, StageSection.Perimeter, StageGroup.Fixed,
            "Наружная грань периметра. В вершине квадрат пробника собирает стены и колонны в размер."),
        new(DimStep.Perim, 2, "Линия периметра", "perimeter", DimLineStyles.Perim, StageSection.Perimeter, StageGroup.Fixed,
            "Размерная линия периметра со смещением наружу."),
        new(DimStep.Faces, 3, "Кэш граней стен", "faces", DimLineStyles.Faces, StageSection.Perimeter, StageGroup.Preparation,
            "До помещений читает боковые и solid-грани всех стен снимка вида в общий кэш. Управляется группой «Периметр». При отладке пишет только журнал; диагностические линии не рисуются.", JournalOnly: true),
        new(DimStep.Finish, 4, "Границы помещений", "room bounds", DimLineStyles.Finish, StageSection.Rooms, StageGroup.Fixed,
            "Для каждого помещения отдельно, по его контуру: чистовая граница и привязка ElementId. Периметр и другие помещения в проход не входят. Галочка видимости управляет слоем этапа."),
        new(DimStep.Weight, 6, "Отсев по весу", "weight filter", DimLineStyles.Weight, StageSection.Rooms, StageGroup.Room,
            "Для каждого помещения отдельно, по его линиям. Короче порога своего веса снимается, равная остаётся. Invisible — всегда. Периметр и линии других помещений в список не попадают."),
        new(DimStep.Offset, 7, "Сдвиг внутрь помещения", "room offset", DimLineStyles.Offset, StageSection.Rooms, StageGroup.Room,
            "Для каждого помещения отдельно, внутрь по его линиям: база по стороне и доп. сдвиг — доля зазора до стены с пределом и округлением до 50 мм. Доп. сдвиг дают только линии Insulation, RoomHole и Brickwork длиннее 500 мм и короче 3000 мм и линии Auxiliary в тех же границах снизу, но короче 1500 мм, при наибольшей площади помещений линии выше порога и зазоре не меньше порога; остальные веса — без доп. сдвига. Короче порога линия — сдвиг меньше на поправку. Периметр и линии других помещений шаг не читает."),
        new(DimStep.RoomMerge, 8, "Склейка линий помещения", "room merge", DimLineStyles.RoomMerge, StageSection.Rooms, StageGroup.Room,
            "Для каждого помещения отдельно, только его линии: нормали в одну сторону, перекрытие, стык или зазор между торцами до допуска коллинеарности — одна линия. Ось — крайняя по нормали сдвига, дальше от границы помещения. Вес — меньший приоритет. Периметр и линии других помещений в пару не входят."),
        new(DimStep.Extend, 11, "Дотягивание концов", "end extend", DimLineStyles.Extend, StageSection.Processing, StageGroup.Plan,
            "До склейки по всему плану, по всем линиям помещений плана. Периметр в список не попадает. Конец тянется к стене впереди (толще «Мин. толщина стены», до «Макс. дотяг до стены»), иначе только для RoomHole и Brickwork — к оси Grid: впереди у линий короче «Макс. длина линии для Grid» (до 3000 мм для RoomHole, до 1500 мм для Brickwork), или пересекающая отрезок без ограничения расстояния, если стены нет и пересекающая ближе цели впереди либо цели впереди нет. Остальные веса до Grid не тянутся. Нет цели — стоит. Пересекаемые перпендикулярные стены толще порога — в Id. Счёт и плотность пишутся сразу.", Optional: true),
        new(DimStep.SmallRoom, 9, "Пары и передача Id", "small room", DimLineStyles.SmallRoom, StageSection.Rooms, StageGroup.Room,
            "Для комнаты отдельно, после склейки линий помещения. До «пара до»: проход пар (совпадающие концы, |Δperp| ≤ «Δperp: малое помещение») — лучшая на оси проигравшей. К счёту только на этом этапе добавляется +1 за нормаль вверх/влево, −1 за обратную. При ничьей решает нормаль вверх/влево; при равной нормали остаются обе. Затем склейка торцами: вдоль до «зазор склейки вдоль оси», поперёк тот же Δperp. Затем (и для больших комнат тоже) Id параллельных стен передаются ближайшей параллельной линии, полностью перекрывающей эту, не дальше «передача Id до»: до «пара до» — линии другого помещения, выше — периметральной; вес и счёт обеих линий пересчитываются. Нет такой линии — Id остаются."),
        new(DimStep.CrossMerge, 12, "Склейка по всему плану", "cross merge", DimLineStyles.CrossMerge, StageSection.Processing, StageGroup.Plan,
            "Склейка жадная: исходные линии (с учётом пересечений) и остаток после каждой склейки сортируются по убыванию счёта; на каждом проходе применяется допустимая пара с большей суммой счёта линии и пары. Линия-кандидат считается всеми коэффициентами после выбора нормали (clash в порог линии не входит, запас текста — вне счёта); итоговые линии пересчитываются по финальному набору. Ось пары выбирается пошагово: 1) середина между линиями — если счёт линии ≥ 7 из 8 возможных, остаётся она; 2) иначе ось исходной линии с большим счётом — если счёт линии ≥ 7 из 8, остаётся она; 3) иначе один сдвиг вдоль нормали на 100–500 мм по расстоянию Gap (≥ 1000..5000 мм) до стен, колонн и линий с отличающейся нормалью сдвига; при росте счёта берётся сдвиг, при снижении или равенстве — возврат в лучшую прежнюю позицию. Точное равенство счёта середины и родителя оставляет середину, если один родитель не обгоняет другой больше чем на DimLineScoreTieShare. При одинаковых нормалях пары нормаль сохраняется; при отличающихся выбирается сторона с большим расстоянием Gap (при равенстве — вверх/влево). Верхняя граница пары отсекает заведомо проигрышные пары до замера геометрии. Ничья — разница от лучшего меньше DimLineScoreTieShare, затем в том же допуске от лучшего счёта исходной линии решает близость к её оси, больший счёт исходной линии, нормаль вверх/влево и наименьшая геометрия результата.", Optional: true),
        new(DimStep.DupRef, 10, "Отбор дублей линий", "duplicates", DimLineStyles.DupRef, StageSection.Processing, StageGroup.Fixed,
            "Сравниваются параллельные линии с перекрытием вдоль не меньше половины их средней длины (короткая линия, целиком лежащая на длинной, сравнивается всегда) и расстоянием поперёк до 3000 мм включительно. Достаточно одной пары граней, совпадающих по проекции вдоль линии с допуском ±50 мм, один к одному, независимо от элемента и веса грани. Удаляются только линии целиком. При одинаковых или похожих наборах решает полный счёт, затем нормаль вверх/влево; при точном равенстве — обе остаются. Победитель забирает грани похожей проигравшей. Линия может быть покрыта несколькими оставшимися линиями, в том числе меньшими; цикл разрешается по счёту и нормали с повторной проверкой покрытия. Grid не участвует в сравнении наборов, но остаётся в размерах. Отбор работает без отладки. Отладка показывает полные дубли исходного снимка.", Optional: true),
        new(DimStep.Dimensions, 13, "Удаление дублей граней", "dimensions", DimLineStyles.References, StageSection.Processing, StageGroup.Fixed,
            "Дубли соседних сегментов до 3000 мм удаляются только при сохранении прямого представителя каждого исходного измерения. Согласованные приоритеты: важнее вес грани (Grid = Auxiliary), периметр выше помещения, затем счёт линии и грани и нормаль вверх/влево. Спорных владельцев выбирает качество полного результата U/C/X/D/M; выбранные опорные сегменты сохраняются до конца отбора. Пустые линии удаляются, концы укорачиваются, внутренние дубли разделяют цепочку. Состав опор фиксируется до размещения. Если после этого у линии остались только грани с весом Auxiliary (Grid не считается), линия удаляется. Отладка — слой 13 DIM References.", Optional: true),
        new(DimStep.CornerJoin, 5, "Сшивка углов", "corner join", DimLineStyles.CornerJoin, StageSection.Rooms, StageGroup.Room,
            "Для каждого помещения отдельно, сразу после границ и до отсева по весу: близкие торцы непараллельных линий сходятся в пересечение осей. Угол и зазор задаются порогами. Invisible пропускается. Торец сшивается один раз; перенос с переворотом или длиной меньше минимума веса отменяется. Периметр и линии других помещений в пару не входят."),
        new(DimStep.Planning, 15, "Размещение размерных линий", "placement", DimLineStyles.Planning, StageSection.Processing, StageGroup.Fixed,
            "После склейки по общим граням подбирает положение оставшихся цепочек, чтобы уменьшить наложения текста. Состав опор и владельцы при поиске не меняются. Перед каждым сдвигом, в том числе при заключительной склейке, проверяет текущий зазор не менее 1000 мм до оси параллельной стены или размерной линии в направлении движения. Сдвиг — только по нормали сдвига с шагом 250 мм, не больше 1000 мм от исходной оси; средний зазор проверяется с учётом выбранных положений всех линий. Заключительная склейка соблюдает тот же шаг и направление для каждой исходной линии. Ограничения стен и нужные измерения сохраняются. Без улучшения оставляет исходное положение. По умолчанию включён. Отладка — слой 15 DIM Placement.", Optional: true),
        new(DimStep.Creation, 16, "Создание размеров и раскладка текста", "create dimensions", DimLineStyles.Text, StageSection.Output, StageGroup.Fixed,
            "Размеры по граням и ElementId линии: NewDimension по цепочкам, плотные первыми; вынос концов, повтор со ссылкой оси при отказе, запасной набор leave-one-out. Затем раскладка текста: расчёт положений, Apply, чтение позиций. Отладка пишет журнал и рисует голубые рамки фактического текста; Warning/Error — всегда."),
        new(DimStep.SharedMerge, 14, "Склейка по общим граням", "shared merge", DimLineStyles.SharedMerge, StageSection.Processing, StageGroup.Fixed,
            "Объединяет параллельные цепочки с совпадающими гранями: сравнение только геометрическое, центры граней в плане не дальше 50 мм, элемент и Id не учитываются; грани, снятые этапом 13, тоже засчитываются. При равной дистанции берёт пару с большим счётом. Счёт пары и счёт новой линии без clash должны быть строго больше 1 и соблюдать пороги этапа 12. Ось проверяется по своим стенам обеих цепочек. Полный счёт результата должен быть не ниже среднего исходных линий, измерения должны сохраниться, а новые дубли сегментов с соседями исключаются. Отладка — слой 14 DIM SharedMerge.", Optional: true),
    ];

    public static readonly StageInfo[] OrderedStages = [.. Stages.OrderBy(static stage => stage.Number)];

    private static readonly Dictionary<DimStep, StageInfo> _byStep = Stages.ToDictionary(static stage => stage.Step);

    public static readonly DimStep[] PreparationSteps = GetStepsInGroup(StageGroup.Preparation);

    public static readonly DimStep[] RoomSteps = GetStepsInGroup(StageGroup.Room);

    public static readonly DimStep[] PlanSteps = GetStepsInGroup(StageGroup.Plan);

    public static StageInfo GetStage(DimStep step) => _byStep[step];

    public static string GetStageNumber(DimStep step) => GetStage(step).Number.ToString("00");

    public static bool IsRoomStep(DimStep step) => _byStep.TryGetValue(step, out StageInfo? stage) && stage.Group == StageGroup.Room;

    public static string GetStageLogTitle(DimStep step) => GetStage(step).LogTitle;

    private static DimStep[] GetStepsInGroup(StageGroup group) => [.. Stages.Where(stage => stage.Group == group).OrderBy(static stage => stage.Number).Select(static stage => stage.Step)];

    public static readonly ThresholdInfo[] Items =
    [
        new(nameof(DimensionThresholds.PerimeterGridMarginMm), "Запас сетки за периметром", Mm, [DimStep.Contour], "Поле flood-fill сетки за габаритом здания."),
        new(nameof(DimensionThresholds.PerimeterGridCellMm), "Ячейка flood-fill сетки", Mm, [DimStep.Contour], "Меньше — точнее контур, но дольше заливка.") { Min = 10 },
        new(nameof(DimensionThresholds.PerimeterMinFacadeLengthMm), "Мин. длина фасадного участка", Mm, [DimStep.Contour], "Короче порога участок не считается фасадом."),
        new(nameof(DimensionThresholds.PerimeterFacadeMaxWythes), "Слоёв фасадного пакета", Count, [DimStep.Contour], "Обшивка, утеплитель и конструкция, включая наружную кожу flood.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PerimeterBearingWallMinMm), "Толщина несущей стены", Mm, [DimStep.Contour], "Стена не тоньше порога — несущая: утеплитель берётся только снаружи от неё, слои и стены внутри здания периметр не берёт.") { Summary = "Стена этой толщины или толще считается несущей; утеплитель учитывается только снаружи." },
        new(nameof(DimensionThresholds.PerimeterSlabMinThicknessMm), "Толщина плиты периметра", Mm, [DimStep.Contour], "Перекрытие толще порога на уровне вида закрывает разрывы контура своим краем, если стены его не замкнули."),
        new(nameof(DimensionThresholds.PerimeterSlabMinAreaM2), "Площадь плиты периметра", M2, [DimStep.Contour], "Перекрытие меньшей площади для закрытия разрывов контура не берётся. Ровно порог берётся."),
        new(nameof(DimensionThresholds.PerimeterSlabCoverMm), "Стена у края плиты", Mm, [DimStep.Contour], "Параллельная стена ближе порога закрывает край плиты; открытый остаток края закрывает разрыв контура. Открытый конец края у угла берётся, только если длиннее порога.") { Summary = "Расстояние, на котором стена считается идущей вдоль края плиты." },
        new(nameof(DimensionThresholds.PerimeterContourGuideMinWidthMm), "Мин. толщина стены контура", Mm, [DimStep.Contour], "Контур — наружная грань самой крайней наружу стены не тоньше порога. Тоньше (обшивка) грань не задаёт и выравнивается по стене.") { Summary = "Минимальная толщина стены, чья наружная грань задаёт контур здания." },
        new(nameof(DimensionThresholds.PerimeterContourGuideMinLengthMm), "Мин. длина крайней стены контура", Mm, [DimStep.Contour], "Крайняя наружу стена задаёт грань, если не короче порога. Все короче — грань самой длинной."),
        new(nameof(DimensionThresholds.ContourCollinearPerpMm), "Допуск коллинеарности", Mm, [DimStep.Contour, DimStep.RoomMerge], "Поперечное смещение, при котором участки считаются одной осью. Контур — коллинеарные стороны. Склейка в помещение — |Δperp| в целых мм и зазор между торцами, ровно порог берётся, ось — крайняя по нормали сдвига, вес порог не меняет.") { Summary = "Допуск смещения участков от общей оси; в помещении также ограничивает зазор между торцами." },
        new(nameof(DimensionThresholds.CollinearGapMm), "Зазор склейки вдоль оси", Mm, [DimStep.Contour, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.SharedMerge], "Допустимый зазор вдоль оси. Перекрытие (зазор < 0) склеивается, вес не влияет. Вложение при склейке: выступ торца короткой за длинную — тот же допуск. На 09: склейка торцами и совпадение концов пары — каждый конец в пределах допуска.") { Summary = "Максимальный зазор вдоль оси, при котором линии можно склеить." },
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

        new(nameof(DimensionThresholds.InsulationMinLengthMm), "Ось: Insulation", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),
        new(nameof(DimensionThresholds.RoomHoleMinLengthMm), "Ось: RoomHole", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),
        new(nameof(DimensionThresholds.BrickworkMinLengthMm), "Ось: Brickwork", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),
        new(nameof(DimensionThresholds.AuxiliaryMinLengthMm), "Ось: Auxiliary", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),

        new(nameof(DimensionThresholds.RoomOffsetBaseRightOrBelowMm), "Сдвиг внутрь помещения: правая / нижняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "База вдоль нормали внутрь комнаты."),
        new(nameof(DimensionThresholds.RoomOffsetBaseLeftOrAboveMm), "Сдвиг внутрь помещения: левая / верхняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], "База вдоль нормали внутрь комнаты."),
        new(nameof(DimensionThresholds.RoomOffsetExtraAreaM2), "Доп. сдвиг внутрь помещения: площадь больше", M2, [DimStep.Offset], "Ровно порог доп. сдвига не даёт."),
        new(nameof(DimensionThresholds.RoomOffsetExtraMinGapMm), "Доп. сдвиг внутрь помещения: мин. зазор", Mm, [DimStep.Offset], "Зазор до оси стены (общий замер). Ровно порог доп. сдвиг даёт; меньше порога или стены нет — без него."),
        new(nameof(DimensionThresholds.RoomOffsetExtraGapShare), "Доп. сдвиг внутрь помещения: доля зазора", Share, [DimStep.Offset], "Доп. сдвиг = зазор × доля, округляется до 50 мм, не больше максимума.") { Max = 1, Summary = "Какую долю зазора до стены добавить к сдвигу." },
        new(nameof(DimensionThresholds.RoomOffsetExtraMaxMm), "Доп. сдвиг внутрь помещения: максимум", Mm, [DimStep.Offset], "Больше этого доп. сдвиг не бывает, даже при большом зазоре."),
        new(nameof(DimensionThresholds.RoomOffsetShortLineMm), "Порог короткой линии", Mm, [DimStep.Offset], "На 07 линия короче порога получает поправку к сдвигу. Ровно порог не считается короткой линией.") { Summary = "Верхняя граница длины для поправки к сдвигу на 07." },
        new(nameof(DimensionThresholds.RoomOffsetShortLineCorrectionMm), "Сдвиг внутрь помещения: поправка короткой линии", Mm, [DimStep.Offset], "Вычитается из сдвига оси, если линия короче порога."),
        new(nameof(DimensionThresholds.WallMinWidthMm), "Мин. толщина стены", Mm, [DimStep.Offset, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Extend], "Стены этой толщины и тоньше игнорируются на всех этапах: цели и квадрат цели дотягивания, пересекаемые отрезком перпендикулярные стены, зазор до оси, фильтр тонких стен, периметр, грани размера. Ровно порог игнорируется; витраж входит в зазор, только если виден на виде.") { Summary = "Стены этой толщины и тоньше не учитываются при построении размеров." },
        new(nameof(DimensionThresholds.AlongProbeStepMm), "Шаг проб вдоль линии", Mm, [DimStep.Finish, DimStep.Offset, DimStep.CrossMerge, DimStep.Dimensions], "Линия делится на равные части около этой длины. Границы помещений — квадрат в середине каждой части. Глубина — среднее расстояние по пробам в серединах частей, каждая до 10 000 мм. Для сдвига учитываются стены и другие размерные линии. Раскладка текста — даль пробы помещения вдоль: MaxAlongProbeMultiples × порог (не ниже шага ElementSearchMm).") { Min = 10, Summary = "Шаг проб при поиске границ, расчёте средней глубины и поиске места для текста." },

        new(nameof(DimensionThresholds.RoomCornerStitchMaxGapMm), "Сшивание угла: зазор торцов до", Mm, [DimStep.CornerJoin], "Торцы двух линий под углом сшивания не дальше порога сходятся в пересечение осей. Ровно порог берётся."),
        new(nameof(DimensionThresholds.RoomCornerStitchMinDeg), "Сшивание угла: угол от", Deg, [DimStep.CornerJoin], "Меньший угол между осями не меньше порога.") { Min = 1, Max = 90 },
        new(nameof(DimensionThresholds.RoomCornerStitchMaxDeg), "Сшивание угла: угол до", Deg, [DimStep.CornerJoin], "Меньший угол между осями не больше порога. Значение от 90° разрешает прямые углы.") { Max = 180 },

        new(nameof(DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2), "Малое помещение: пара до", M2, [DimStep.SmallRoom], "До этого порога включительно — проход пар и склейка торцами; Id параллельных стен уходят ближайшей линии другого помещения. Выше — только передача Id ближайшей периметральной линии.") { Summary = "Предельная площадь комнаты для прохода пар и склейки торцами." },
        new(nameof(DimensionThresholds.SmallRoomCollinearPerpMm), "Δperp: малое помещение", Mm, [DimStep.SmallRoom], "Макс. |Δperp| для прохода пар и склейки торцами на 09. Ровно порог берётся. Порог один для любых нормалей сдвига.") { Summary = "Поперечный допуск пар в комнате, одинаковый для любых нормалей сдвига." },

        new(nameof(DimensionThresholds.MergeMaxPerpMm), "Δperp: склейка пар", Mm, [DimStep.CrossMerge, DimStep.SharedMerge], "Максимальное поперечное расстояние между осями линий для объединения в пару независимо от направления сдвига (по умолчанию 1500 мм).") { Summary = "Поперечный допуск склейки пар." },
        new(nameof(DimensionThresholds.MergeWallAxisMinMm), "Склейка: мин. до оси стены", Mm, [DimStep.RoomMerge, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.SharedMerge], "Сдвигаемая линия и параллельная стена вдоль её прежнего отрезка. Обе на месте — не проверяется. К стене со своей стороны: если одна из линий уже стояла ближе порога, новая ось не ближе этого зазора, иначе не ближе порога. Через ось стены сдвинутой линией — полный порог (300 мм). При запасном сдвиге от блокирующей стены — отступ на порог дальше по нормали сдвига. Ровно порог и ровно прежний зазор берутся. Длина стены, сторона, своя она или чужая — не важны; коллинеарные в пределах 50 мм не проверяются.") { Summary = "Минимальный зазор до параллельной стены при сдвиге; уже тесный зазор со своей стороны нельзя уменьшать." },
        new(nameof(DimensionThresholds.OwnWallMaxMm), "Макс. от своей оси", Mm, [DimStep.RoomMerge, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.DupRef, DimStep.SharedMerge], "Свои стены — стены, чей Id записан на линии. Ось дальше порога от хоть одной своей параллельной стены или ближайшего торца перпендикулярной стены (пересекающие стену размеры дают зазор 0) любой линии пары — пару не берём. Если свои стены лежат по обе стороны оси, расстояние между крайними стенами разных сторон (от стены до стены поперёк оси) также не должно превышать порог. Действует единый предел 1500 мм как для попутных, так и для встречных нормалей. На 08, 12 и 14 это новая ось склейки; на 09 — ось проигравшей (пара), новая ось склейки торцами и ось получателя при передаче Id; на 10 — проверка при передаче граней похожей проигравшей линии. Своих таких стен нет — пару берём. На 08 и 12 при поперечном зазоре до 50 мм проверка пропускается. На 14 и при проходе пар 09 она обязательна.") { Summary = "Макс. расстояние оси до своей стены (и от стены до стены, если они по обе стороны линии)." },
        new(nameof(DimensionThresholds.CriticalDensityStepMm), "Критический шаг плотности", Mm, [DimStep.CrossMerge, DimStep.Dimensions], $"Линия плотная, если у n размеров подряд (n от 1 до {DimensionReferenceDensity.MaxDimensionsInRow}) средняя длина короче n × порог: один короче порога, два подряд в среднем — 2 × порог и так далее (150, 100, 150 — среднее 133 < 150, плотная); ровно n × порог (три по 150 мм) — не плотная. Длинный размер входит в ряд и поднимает среднее. Длина линии не важна. Размеры плотных рядов — тесные. Склейки плотностью не режутся: коэффициент плотности DimLineScore от порога не зависит: равномерно от −1 (шаг ≤ 50 мм) до 1 (шаг ≥ 500 мм). У всех пар проверяются два минимума: линии и пары. Очередь склейки выбирает лучший общий счёт по безопасной верхней границе.") { Min = 1, Summary = "Порог тесноты размеров; влияет только на пометку crowded в логе, на счёт линии не влияет." },
        new(nameof(DimensionThresholds.MeanDensityBestFacesPerMeter), "Лучшая средняя плотность", FacesPerMeter, [DimStep.CrossMerge], "Плотность граней на метр длины линии (N / Lм), при которой или ниже которой коэффициент MeanDensity даёт максимальный балл +1. По умолчанию 1.0 гр/м (1 грань на 1 метр).") { Min = 0, Summary = "Плотность граней на метр длины линии для максимального балла MeanDensity (+1)." },
        new(nameof(DimensionThresholds.MeanDensityWorstFacesPerMeter), "Худшая средняя плотность", FacesPerMeter, [DimStep.CrossMerge], "Плотность граней на метр длины линии (N / Lм), при которой коэффициент MeanDensity даёт минимальный балл −1. При плотности ≤ лучшей даётся +1, между ними линейно. По умолчанию 10.0 гр/м (1 грань на 100 мм).") { Min = 0.1, Summary = "Плотность граней на метр длины линии для минимального балла MeanDensity (−1)." },


        new(nameof(DimensionThresholds.PairOwnWallBestGapMm), "Свои стены: полный бонус до оси", Mm, [DimStep.CrossMerge], "Расстояние от окончательной оси склейки до самой дальней своей параллельной стены по BoundaryElementIds (а если свои параллельные стены лежат по обе стороны оси — расстояние от стены до стены поперёк оси): до этого порога OwnWall = 1. Своих параллельных стен нет, но есть свои перпендикулярные — OwnWall = 1. Иначе (нет стен или только наклонные) — OwnWall = 0.") { Summary = "Расстояние до дальней своей стены (или между стенами разных сторон), в пределах которого действует полный бонус." },
        new(nameof(DimensionThresholds.PairOwnWallPenaltyGapMm), "Свои стены: полный штраф до оси", Mm, [DimStep.CrossMerge], "От этого расстояния до самой дальней своей параллельной стены (или от стены до стены, если они по обе стороны оси) OwnWall = −1; между порогами — линейно от 1 до −1. Если порог не больше порога бонуса, OwnWall сразу меняется с 1 на −1 при превышении порога бонуса.") { Summary = "Расстояние до дальней своей стены (или между стенами разных сторон), с которого действует полный штраф." },

        new(nameof(DimensionThresholds.ReachMaxMm), "Макс. длина линии для Grid", Mm, [DimStep.Extend], "Каждый конец дотягивается независимо. Ось Grid впереди берётся только для весов RoomHole (до 3000 мм) и Brickwork (до 1500 мм) у линий короче этого порога; ровно порог и длиннее конец к Grid впереди не тянется. Если стены впереди нет и пересекающая линию Grid ближе цели впереди или цели впереди нет, у RoomHole и Brickwork берётся её Id без удлинения и без ограничения расстояния. Остальные веса к Grid не тянутся.") { Summary = "Максимальная длина линии, при которой конец может тянуться к оси Grid впереди." },
        new(nameof(DimensionThresholds.ReachPastWallMm), "За ось стены", Mm, [DimStep.Extend], "Конец заходит за ось взятой стены на эту величину."),

        new(nameof(DimensionThresholds.MergeLineMinScore), "Мин. счёт линии", Points, [DimStep.CrossMerge, DimStep.SharedMerge], "Счёт готовой линии без clash должен быть не ниже настроенного минимума. На 12 выбирается склейка с большей суммой счёта линии и пары. На 14 счёт без clash должен также быть строго больше 1, а полный счёт — не ниже среднего исходных линий. По умолчанию 1, максимум 3.") { Min = 0, Max = 3, LegacyMax = 5, Summary = "Минимальный счёт готовой линии без clash. На 14 он также должен быть строго больше 1." },
        new(nameof(DimensionThresholds.MergePairMinScore), "Мин. счёт пары", Points, [DimStep.CrossMerge, DimStep.SharedMerge], "DimPairScore: Rooms Overlap Shift Collinearity Common EndGap WallBetween Duplicates Center, до 9. Common = max(доля общих граней, bonus), bonus = 2·(W/(W+1)) − 1, W — сумма (число живых параллельных линий с общей опорой − 1); один элемент у двух линий даёт 0, у пяти — 0,6. По умолчанию минимум 1, максимум 3. На 12 ровно порог проходит. На 14 счёт должен также быть строго больше 1. Сначала проверяется ближайшая пара, при равной дистанции — пара с большим счётом.") { Min = 0, Max = 3, LegacyMax = 13, Summary = "Минимальный счёт исходной пары. На 14 он также должен быть строго больше 1." },
        new(nameof(DimensionThresholds.DimLineScoreTieShare), "Ничья по счёту", Share, [DimStep.SmallRoom, DimStep.CrossMerge, DimStep.DupRef, DimStep.Dimensions, DimStep.Planning], "Счета ближе порога к лучшему в группе считаются равными. На 09 и 10 решает нормаль вверх или влево; при равной нормали остаются обе линии. На 12 сравнивается сумма счётов линии и пары: при ничьей с учётом того же допуска по счёту исходной линии решает близость к оси лучшей линии, затем больший счёт исходной линии, нормаль, геометрия результата (смещение, начало, конец) и наименьшие TraceId родителей; склейка не отменяется. На 13 спорных владельцев выбирает качество полного результата при обязательной сохранности измерений. В размещении при равных ходах разных линий двигается линия с худшим счётом; при равенстве — с нормалью вниз/вправо. При равном направлении решение не выбирается; Длина не решает. Нулевой порог оставляет только точные ничьи.") { Max = 1, Summary = "Допуск ничьей по счёту для отбора, склейки, общих граней и размещения." },
        new(nameof(DimensionThresholds.SimilarLineLengthMm), "Похожие линии: Δдлины", Mm, [DimStep.DupRef], "Максимальная разница длин пары для выбора победителя. Ровно порог берётся.") { Min = 0 },
        new(nameof(DimensionThresholds.SimilarLineEndMm), "Похожие линии: Δконца", Mm, [DimStep.DupRef], "Максимальная разница начал и концов вдоль общей оси. Ровно порог берётся.") { Min = 0 },

        new(nameof(DimensionThresholds.DimensionLineOverhangMm), "Вынос размерной линии", Mm, [DimStep.Creation], "Каждый конец удлиняется перед созданием размера."),
        new(nameof(DimensionThresholds.PlanAxisRows), "Шагов сдвига линии", Count, [DimStep.Planning], "Ось цепочки пробуется только по нормали сдвига: 250, 500, … N × 250 мм. Предел 1000 мм ограничивает перебор четырьмя шагами, даже если N больше. Ноль оставляет исходную ось. Шаг не зависит от размера текста.") { Min = 0, Integer = true, Summary = "Число шагов по 250 мм вдоль нормали; общий сдвиг до 1000 мм." },
        new(nameof(DimensionThresholds.PlanMaxChainProbes), "Проб на линию", Count, [DimStep.Planning], "Новых положений на линию в поиске; лимит общий для всех линий, парный ход тратит пробы обеих.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PlanMaxSimulations), "Предел раскладок на вид", Count, [DimStep.Planning], "Защитный общий предел раскладок текста на поиск; исчерпан — сохраняется лучший найденный план.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.CrossesToleranceMm), "Допуск выхода за пересекаемую грань", Mm, [DimStep.Planning], "Ось может уйти за край элемента, грань которого она пересекала, не дальше порога; дальше ход отвергается (crosses).") { Min = 0 },
        new(nameof(DimensionThresholds.RetainedLineMinLengthMm), "Мин. длина остатка линии", Mm, [DimStep.Dimensions], "После укорочения остаток линии короче порога удаляется; ровно порог сохраняется.") { Min = 0 },
        new(nameof(DimensionThresholds.EdgeGridSegmentMaxMm), "Крайняя ось Grid: макс. сегмент", Mm, [DimStep.Dimensions], "Крайняя ось Grid снимается, если соседний сегмент длиннее порога или не вмещает текст; ровно порог и короче остаётся.") { Min = 0 },
        new(nameof(DimensionThresholds.HandOffCoverToleranceMm), "Допуск покрытия при передаче Id", Mm, [DimStep.SmallRoom], "Линия-получатель считается покрывающей, если не дотягивает до края отдающей линии не больше допуска.") { Summary = "Допуск, на который линия-получатель может не доходить до краёв отдающей линии при передаче Id параллельных стен." },
        new(nameof(DimensionThresholds.ParallelWallAxisMaxMm),"Макс. от оси параллельной стены", Mm, [DimStep.Perim, DimStep.Dimensions], "Поперечный отступ периметра дальше порога от оси параллельной стены не делается. Грань размера дальше порога от линии не берётся. Склейку ограничивают попутные и встречные пороги.") { Summary = "Максимальный поперечный отступ от оси параллельной стены для периметра и граней размера." },

        new(nameof(DimensionThresholds.TextLineMinNeighborLengthMm), "Текст на линии: мин. длина соседа", Mm, [DimStep.Creation], "Одиночный короткий между длинными ищет на линии только при соседе не короче порога и только к большему соседу. Иначе — сразу ряды.") { Summary = "Минимальная длина соседа, при которой текст короткого сегмента сначала ищет место на линии." },
    ];
}
