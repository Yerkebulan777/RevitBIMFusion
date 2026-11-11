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
    private const string FacesPerMeter = "гр/м";

    public static readonly StageInfo[] Stages =
    [
        new(DimStep.Contour, "Контур здания", StageGroup.Fixed,
            "Наружная грань периметра. В вершине квадрат пробника собирает стены и колонны в размер."),
        new(DimStep.Perim, "Линия периметра", StageGroup.Fixed,
            "Размерная линия периметра со смещением наружу."),
        new(DimStep.Faces, "Кэш граней стен", StageGroup.Preparation,
            "До помещений читает боковые и solid-грани всех стен снимка вида в общий кэш. Управляется группой «Периметр». При отладке пишет только журнал; диагностические линии не рисуются.", JournalOnly: true),
        new(DimStep.Finish, "Границы помещений", StageGroup.Fixed,
            "Для каждого помещения отдельно, по его контуру: чистовая граница и привязка ElementId. Периметр и другие помещения в проход не входят. Галочка видимости управляет слоем этапа."),
        new(DimStep.Weight, "Отсев по весу", StageGroup.Room,
            "Для каждого помещения отдельно, по его линиям. Короче порога своего веса снимается, равная остаётся. Invisible — всегда. Периметр и линии других помещений в список не попадают."),
        new(DimStep.Offset, "Сдвиг внутрь помещения", StageGroup.Room,
            "Для каждого помещения отдельно, внутрь по его линиям: база по стороне и одна ступень, если площадь и зазор до стены оба выше порога. Сложная форма получает дополнительную поправку при площади выше 1-й ступени и зазоре не меньше её порога. Короче порога линия — сдвиг меньше на поправку. Периметр и линии других помещений шаг не читает."),
        new(DimStep.RoomMerge, "Склейка линий помещения", StageGroup.Room,
            "Для каждого помещения отдельно, только его линии: нормали в одну сторону, перекрытие, стык или зазор между торцами до допуска коллинеарности — одна линия. Ось — крайняя по нормали сдвига, дальше от границы помещения. Вес — меньший приоритет. Периметр и линии других помещений в пару не входят."),
        new(DimStep.Extend, "Дотягивание концов", StageGroup.Plan,
            "До склейки по всему плану, по всем линиям помещений плана. Периметр в список не попадает. Конец тянется к стене впереди, иначе к оси Grid. Нет цели — стоит. Пересекаемые перпендикулярные стены не тоньше порога — в Id. Счёт и плотность пишутся сразу."),
        new(DimStep.SmallRoom, "Пары малого помещения", StageGroup.Room,
            "Для комнаты отдельно, после склейки линий помещения. До «пара до»: проход пар (совпадающие концы, |Δperp| ≤ «Δperp: малое помещение») — лучшая на оси проигравшей; ≤ «площадь до» ещё убирает параллельные Id. К счёту только на этом этапе добавляется +1 за нормаль вверх/влево, −1 за обратную. При ничьей решает нормаль вверх/влево; при равной нормали остаются обе. Затем склейка торцами: вдоль до «зазор склейки вдоль оси», поперёк тот же Δperp (встречные нормали — вдвое меньше). Выше «пара до» — у линий Insulation снимаются Id утеплителя, вес и счёт пересчитываются. В конце у линий, где остались только перпендикулярные стены, снимается нормаль сдвига: ось та же, в ничьих по нормали линия нейтральна, встречной не считается, на размещении двигается в обе стороны, текст — вверх/влево."),
        new(DimStep.CrossMerge, "Склейка по всему плану", StageGroup.Plan,
            "Склейка жадная: на каждом проходе применяется допустимая пара с большей суммой счёта линии и пары; ничья в пределах допуска решается нормалью, затем первой по позиции. Площадь, плотность, запас текста и теснота на этом этапе не считаются и в счёт не входят; итоговые линии пересчитываются полностью. Дешёвые коэффициенты дают верхнюю границу для порогов и ленивой очереди; коллизии и уникальность считаются только для ещё способных выиграть вариантов. После склейки изменяемые оценки всех пар сбрасываются, прежние отказы проверяются заново. Оси: обе исходные и середина между ними; каждую проверяют стены и оба направления нормали. Если все оси запрещены стенами, пробуется запасной сдвиг. Duplicates входит в счёт пары один раз. Ничья — разница от лучшего меньше DimLineScoreTieShare, затем нормаль вверх/влево, затем наименьшая геометрия результата."),
        new(DimStep.DupRef, "Отбор дублей линий", StageGroup.Fixed,
            "Сравниваются параллельные линии с перекрытием вдоль не менее 300 мм и расстоянием поперёк до 3000 мм включительно. Нужны минимум две пары граней, совпадающих по проекции вдоль линии с допуском ±15 мм, один к одному, независимо от элемента и веса грани. Удаляются только линии целиком. При одинаковых или похожих наборах решает полный счёт, затем нормаль вверх/влево; при точном равенстве — обе остаются. Победитель забирает грани похожей проигравшей. Линия может быть покрыта несколькими оставшимися линиями, в том числе меньшими; цикл разрешается по счёту и нормали с повторной проверкой покрытия. Grid не участвует в сравнении наборов, но остаётся в размерах. Отбор работает без отладки. Отладка показывает полные дубли исходного снимка."),
        new(DimStep.Dimensions, "Удаление дублей граней", StageGroup.Fixed,
            "Дубли соседних сегментов до 3000 мм удаляются только при сохранении прямого представителя каждого исходного измерения. Согласованные приоритеты: важнее вес грани (Grid = Auxiliary), периметр выше помещения, затем счёт линии и грани и нормаль вверх/влево. Спорных владельцев выбирает качество полного результата U/C/X/D/M; выбранные опорные сегменты сохраняются до конца отбора. Пустые линии удаляются, концы укорачиваются, внутренние дубли разделяют цепочку. Состав опор фиксируется до размещения. Если после этого у линии остались только грани с весом Auxiliary (Grid не считается), линия удаляется. Отладка — слой 13 DIM References."),
        new(DimStep.CornerJoin, "Сшивка углов", StageGroup.Room,
            "Для каждого помещения отдельно, сразу после границ и до отсева по весу: близкие торцы непараллельных линий сходятся в пересечение осей. Угол и зазор задаются порогами. Invisible пропускается. Торец сшивается один раз; перенос с переворотом или длиной меньше минимума веса отменяется. Периметр и линии других помещений в пару не входят."),
        new(DimStep.Planning, "Размещение размерных линий", StageGroup.Fixed,
            "После удаления дублей граней подбирает положение оставшихся цепочек, чтобы уменьшить наложения текста. Состав опор и владельцы при поиске не меняются. Перед каждым сдвигом, в том числе при заключительной склейке, проверяет текущий зазор не менее 1000 мм до оси параллельной стены или размерной линии в направлении движения. Сдвиг — только по нормали сдвига (у линии без нормали сдвига — в обе стороны) с шагом 250 мм, не больше 1000 мм от исходной оси; средний зазор проверяется с учётом выбранных положений всех линий. Заключительная склейка соблюдает тот же шаг и направление для каждой исходной линии. Ограничения стен и нужные измерения сохраняются. Без улучшения оставляет исходное положение. По умолчанию включён. Отладка — слой 14 DIM Placement."),
        new(DimStep.Creation, "Создание размеров и раскладка текста", StageGroup.Fixed,
            "Размеры по граням и ElementId линии: NewDimension по цепочкам, плотные первыми; вынос концов, повтор со ссылкой оси при отказе, запасной набор leave-one-out. Затем раскладка текста: расчёт положений, Apply, чтение позиций. Отладка пишет журнал и рисует голубые рамки фактического текста; Warning/Error — всегда."),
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
        DimStep.SmallRoom => 9,
        DimStep.DupRef => 10,
        DimStep.Extend => 11,
        DimStep.CrossMerge => 12,
        DimStep.Planning => 14,
        DimStep.Dimensions => 13,
        DimStep.Creation => 15,
        _ => (int)step,
    }).ToString("00");

    public static bool IsRoomStep(DimStep step) => _byStep.TryGetValue(step, out StageInfo? stage) && stage.Group == StageGroup.Room;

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
        DimStep.CornerJoin => "corner join",
        _ => step.ToString(),
    };

    private static DimStep[] GetStepsInGroup(StageGroup group) => [.. Stages.Where(stage => stage.Group == group).OrderBy(stage => GetStageNumber(stage.Step)).Select(static stage => stage.Step)];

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
        new(nameof(DimensionThresholds.CollinearGapMm), "Зазор склейки вдоль оси", Mm, [DimStep.Contour, DimStep.SmallRoom, DimStep.CrossMerge], "Допустимый зазор вдоль оси. Перекрытие (зазор < 0) склеивается, вес не влияет. Вложение при склейке: выступ торца короткой за длинную — тот же допуск. На 09: склейка торцами и совпадение концов пары — каждый конец в пределах допуска.") { Summary = "Максимальный зазор вдоль оси, при котором линии можно склеить." },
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
        new(nameof(DimensionThresholds.AlongProbeStepMm), "Шаг проб вдоль линии", Mm, [DimStep.Finish, DimStep.Offset, DimStep.CrossMerge, DimStep.Dimensions], "Линия делится на равные части около этой длины. Границы помещений — квадрат в середине каждой части. Глубина — среднее расстояние по пробам в серединах частей, каждая до 10 000 мм. Для сдвига учитываются стены и другие размерные линии. Раскладка текста — даль пробы помещения вдоль: MaxAlongProbeMultiples × порог (не ниже шага ElementSearchMm).") { Min = 10, Summary = "Шаг проб при поиске границ, расчёте средней глубины и поиске места для текста." },

        new(nameof(DimensionThresholds.RoomCornerStitchMaxGapMm), "Сшивание угла: зазор торцов до", Mm, [DimStep.CornerJoin], "Торцы двух линий под углом сшивания не дальше порога сходятся в пересечение осей. Ровно порог берётся."),
        new(nameof(DimensionThresholds.RoomCornerStitchMinDeg), "Сшивание угла: угол от", Deg, [DimStep.CornerJoin], "Меньший угол между осями не меньше порога.") { Min = 1, Max = 90 },
        new(nameof(DimensionThresholds.RoomCornerStitchMaxDeg), "Сшивание угла: угол до", Deg, [DimStep.CornerJoin], "Меньший угол между осями не больше порога. Значение от 90° разрешает прямые углы.") { Max = 180 },

        new(nameof(DimensionThresholds.SmallRoomWinnerMaxAreaM2), "Малое помещение: площадь до", M2, [DimStep.SmallRoom], "До этого порога включительно — полный проход пар: победитель, ось на проигравшем, из Id убираются параллельные стены."),
        new(nameof(DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2), "Малое помещение: пара до", M2, [DimStep.SmallRoom], "До этого порога включительно — проход пар и склейка торцами. Выше «площадь до» — без чистки Id. Выше «пара до» — у линий Insulation снимаются Id утеплителя, вес и счёт пересчитываются.") { Summary = "Предельная площадь комнаты для прохода пар и склейки торцами." },
        new(nameof(DimensionThresholds.SmallRoomCollinearPerpMm), "Δperp: малое помещение", Mm, [DimStep.SmallRoom], "Макс. |Δperp| для прохода пар и склейки торцами на 09. Ровно порог берётся. Попутные нормали сдвига — порог, встречные — половина порога.") { Summary = "Поперечный допуск пар в комнате; для встречных направлений сдвига — вдвое меньше." },

        new(nameof(DimensionThresholds.InsulationMergePerpMm), "Δperp: утеплитель", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом утеплителя. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.RoomHoleMergePerpMm), "Δperp: отверстие", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом отверстия. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.BrickworkMergePerpMm), "Δperp: кладка", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом кладки. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.AuxiliaryMergePerpMm), "Δperp: вспомогательная", Mm, [DimStep.CrossMerge], "Поперечный допуск пары с весом вспомогательной. Разный вес — среднее двух порогов. Нормали друг на друга — порог вдвое."),
        new(nameof(DimensionThresholds.SameRoomMergePerpExtraMm), "Δperp: общая комната или обе без комнат", Mm, [DimStep.CrossMerge], "Добавка к общему допуску, если у пары есть общая комната или обе линии без помещений. Встречные нормали делят сумму на 2; для коллинеарной пары полученный допуск дополнительно делится на 2.") { Summary = "Добавка к поперечному допуску для общей комнаты или двух линий без комнат." },
        new(nameof(DimensionThresholds.MergeWallAxisMinMm), "Склейка: мин. до оси стены", Mm, [DimStep.CrossMerge], "Сдвигаемая линия и параллельная стена вдоль её прежнего отрезка. Обе на месте — не проверяется. От стены — можно (но не ближе жёсткого пола). К стене: граница — ближайший прежний зазор пары с той же стороны больше 0 (линия на месте тоже), но не больше порога: уже ближе порога — новая ось не ближе этого зазора, иначе не ближе порога. Линия на оси стены порог не ослабляет. Через ось стены сдвинутой линией — полный порог. Ровно порог и ровно прежний зазор берутся. Длина стены, сторона, своя она или чужая — не важны.") { Summary = "Минимальный зазор до параллельной стены при сдвиге к ней; уже тесный зазор нельзя уменьшать." },
        new(nameof(DimensionThresholds.MergeWallAxisHardMinMm), "Склейка: пол нового отступа до оси стены", Mm, [DimStep.CrossMerge], "Новый отступ склейки не ближе порога к оси параллельной стены, перекрывающей вдоль хоть одну линию пары. Если линия уже стояла ближе с той же стороны стены, допускается сохранить или увеличить ближайший прежний положительный зазор пары. При переходе через ось стены это исключение не действует. Ровно граница берётся. Если задан выше «мин. до оси стены» — действует он с тем же исключением прежнего зазора. Линии пары, коллинеарные в пределах 50 мм, пол не проверяют.") { Summary = "Минимальный новый отступ до оси стены; прежний меньший зазор можно сохранить или увеличить." },
        new(nameof(DimensionThresholds.OwnWallMaxMm), "Макс. от своей оси", Mm, [DimStep.RoomMerge, DimStep.SmallRoom, DimStep.CrossMerge], "Свои стены — стены, чей Id записан на линии. Ось дальше порога от хоть одной своей параллельной стены или ближайшего торца перпендикулярной стены (пересекающие стену размеры дают зазор 0) любой линии пары — пару не берём. У склеек со встречными нормалями сдвига максимальное расстояние вдвое меньше; у прохода пар 09 — полный порог. На 08 и 12 это новая ось склейки; на 09 — ось проигравшей (пара) и новая ось склейки торцами. Своих таких стен нет — пару берём. У склеек при поперечном зазоре до 50 мм проверка пропускается; у прохода пар 09 — нет.") { Summary = "Макс. расстояние оси до своей стены (до оси параллельной или торца перпендикулярной); встречные нормали — вдвое меньше." },
        new(nameof(DimensionThresholds.CriticalDensityStepMm), "Критический шаг плотности", Mm, [DimStep.CrossMerge, DimStep.Dimensions], $"Линия плотная, если у n размеров подряд (n от 1 до {DimensionReferenceDensity.MaxDimensionsInRow}) средняя длина короче n × порог: один короче порога, два подряд в среднем — 2 × порог и так далее (150, 100, 150 — среднее 133 < 150, плотная); ровно n × порог (три по 150 мм) — не плотная. Длинный размер входит в ряд и поднимает среднее. Длина линии не важна. Размеры плотных рядов — тесные. Склейки плотностью не режутся: коэффициент плотности DimLineScore: −1 — критическая линия (тесные есть), 0 — шаг меньше 2 × порог, иначе 1. У всех пар проверяются два минимума: линии и пары. Очередь склейки выбирает лучший общий счёт по безопасной верхней границе.") { Min = 1, Summary = "Базовый порог тесноты размеров: для ряда из нескольких размеров порог растёт с их количеством." },
        new(nameof(DimensionThresholds.MeanDensityBestFacesPerMeter), "Лучшая средняя плотность", FacesPerMeter, [DimStep.CrossMerge], "Плотность граней на метр длины линии (N / Lм), при которой или ниже которой коэффициент MeanDensity даёт максимальный балл +1. По умолчанию 1.0 гр/м (1 грань на 1 метр).") { Min = 0, Summary = "Плотность граней на метр длины линии для максимального балла MeanDensity (+1)." },
        new(nameof(DimensionThresholds.MeanDensityWorstFacesPerMeter), "Худшая средняя плотность", FacesPerMeter, [DimStep.CrossMerge], "Плотность граней на метр длины линии (N / Lм), при которой коэффициент MeanDensity даёт минимальный балл −1. При плотности ≤ лучшей даётся +1, между ними линейно. По умолчанию 10.0 гр/м (1 грань на 100 мм).") { Min = 0.1, Summary = "Плотность граней на метр длины линии для минимального балла MeanDensity (−1)." },


        new(nameof(DimensionThresholds.PairOwnWallBestGapMm), "Свои стены: полный бонус до оси", Mm, [DimStep.CrossMerge], "Расстояние от окончательной оси склейки до самой дальней своей параллельной стены по BoundaryElementIds: до этого порога OwnWall = 1. Своих параллельных стен нет, но есть свои перпендикулярные — OwnWall = 1. Иначе (нет стен или только наклонные) — OwnWall = 0.") { Summary = "Расстояние до самой дальней своей параллельной стены, в пределах которого действует полный бонус." },
        new(nameof(DimensionThresholds.PairOwnWallPenaltyGapMm), "Свои стены: полный штраф до оси", Mm, [DimStep.CrossMerge], "От этого расстояния до самой дальней своей параллельной стены OwnWall = −1; между порогами — линейно от 1 до −1. Если порог не больше порога бонуса, OwnWall сразу меняется с 1 на −1 при превышении порога бонуса.") { Summary = "Расстояние до самой дальней своей параллельной стены, начиная с которого действует полный штраф." },

        new(nameof(DimensionThresholds.ReachMinWidthMm), "Стена-цель не тоньше", Mm, [DimStep.Extend], "Ровно порог берётся. Цель дотягивания на конце и стены в квадрате цели."),
        new(nameof(DimensionThresholds.ReachMaxMm), "Макс. до оси Grid", Mm, [DimStep.Extend], "Дальше ось не берётся. Каждый конец дотягивается независимо. Если пересекающая линию Grid ближе оси впереди, берётся её Id без удлинения. При равной дальности конец идёт к оси впереди.") { Summary = "Максимальное расстояние, на которое конец линии тянется к оси Grid." },
        new(nameof(DimensionThresholds.ReachPastWallMm), "За ось стены", Mm, [DimStep.Extend], "Конец заходит за ось взятой стены на эту величину."),

        new(nameof(DimensionThresholds.MergeLineMinScore), "Мин. счёт линии", Points, [DimStep.CrossMerge], "Кандидаты, прошедшие порог пары: сумма gap own prop len meanDens готовой линии (до 5) должна быть не меньше порога; ровно порог проходит. Из прошедших выбирается склейка с большей суммой счёта линии и пары. По умолчанию 0. Отказ в логе — line-score с коэффициентами.") { Min = 0, Max = 5, Summary = "Минимальный счёт готовой линии для склейки; выбор лучшей — по сумме линии и пары." },
        new(nameof(DimensionThresholds.MergePairMinScore), "Мин. счёт пары", Points, [DimStep.CrossMerge], "DimPairScore: Rooms Overlap Shift Collinearity Common Unique WallBetween Duplicates Center, до 9. Common = max(доля общих граней, bonus), bonus = 2·(W/(W+1)) − 1, W — сумма (число живых параллельных линий с общей опорой − 1); один элемент у двух линий даёт 0, у пяти — 0,6. По умолчанию минимум 0. Проверяется первым; ровно порог проходит. Отказ — pair-score.") { Min = 0, Max = 9, LegacyMax = 13, Summary = "Минимальный счёт исходной пары; проверяется первым." },
        new(nameof(DimensionThresholds.DimLineScoreTieShare), "Ничья по счёту", Share, [DimStep.SmallRoom, DimStep.CrossMerge, DimStep.DupRef, DimStep.Dimensions, DimStep.Planning], "Счета ближе порога к лучшему в группе считаются равными. На 09 и 10 решает нормаль вверх или влево; при равной нормали остаются обе линии. На 12 сравнивается сумма счётов линии и пары: при ничьей решает нормаль, затем геометрия результата (смещение, начало, конец) и наименьшие TraceId родителей; склейка не отменяется. На 13 спорных владельцев выбирает качество полного результата при обязательной сохранности измерений. В размещении при равных ходах разных линий двигается линия с худшим счётом; при равенстве — с нормалью вниз/вправо. При равном направлении решение не выбирается; зеркальные оси одной линии без нормали сдвига решаются в пользу стороны вверх/влево. Длина не решает. Нулевой порог оставляет только точные ничьи.") { Max = 1, Summary = "Допуск ничьей по счёту для отбора, склейки, общих граней и размещения." },
        new(nameof(DimensionThresholds.DuplicateLineMinOverlapMm), "Дубли линий: перекрытие вдоль", Mm, [DimStep.DupRef], "Перекрытие должно быть не меньше порога.") { Min = DimensionThresholds.MinimumDuplicateLineOverlapMm },
        new(nameof(DimensionThresholds.SimilarLineLengthMm), "Похожие линии: Δдлины", Mm, [DimStep.DupRef], "Максимальная разница длин пары для выбора победителя. Ровно порог берётся.") { Min = 0 },
        new(nameof(DimensionThresholds.SimilarLineEndMm), "Похожие линии: Δконца", Mm, [DimStep.DupRef], "Максимальная разница начал и концов вдоль общей оси. Ровно порог берётся.") { Min = 0 },
        new(nameof(DimensionThresholds.SimilarLineSharedShare), "Похожие линии: доля общих граней", Share, [DimStep.DupRef], "Минимальная доля геометрически совпадающих граней каждой линии. Grid не считается; пустые наборы пару не дают.") { Max = 1 },

        new(nameof(DimensionThresholds.DimensionLineOverhangMm), "Вынос размерной линии", Mm, [DimStep.Creation], "Каждый конец удлиняется перед созданием размера."),
        new(nameof(DimensionThresholds.PlanAxisRows), "Шагов сдвига линии", Count, [DimStep.Planning], "Ось цепочки пробуется только по нормали сдвига: 250, 500, … N × 250 мм. Предел 1000 мм ограничивает перебор четырьмя шагами, даже если N больше. Ноль оставляет исходную ось. Шаг не зависит от размера текста.") { Min = 0, Integer = true, Summary = "Число шагов по 250 мм вдоль нормали; общий сдвиг до 1000 мм." },
        new(nameof(DimensionThresholds.PlanMaxChainProbes), "Проб на линию", Count, [DimStep.Planning], "Новых положений на линию в поиске; лимит общий для всех линий, парный ход тратит пробы обеих.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PlanMaxSimulations), "Предел раскладок на вид", Count, [DimStep.Planning], "Защитный общий предел раскладок текста на поиск; исчерпан — сохраняется лучший найденный план.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.CrossesToleranceMm), "Допуск выхода за пересекаемую грань", Mm, [DimStep.Planning], "Ось может уйти за край элемента, грань которого она пересекала, не дальше порога; дальше ход отвергается (crosses).") { Min = 0 },
        new(nameof(DimensionThresholds.RetainedLineMinLengthMm), "Мин. длина остатка линии", Mm, [DimStep.Dimensions], "После укорочения остаток линии короче порога удаляется; ровно порог сохраняется.") { Min = 0 },
        new(nameof(DimensionThresholds.ParallelWallAxisMaxMm), "Макс. от оси параллельной стены", Mm, [DimStep.Perim, DimStep.Dimensions], "Поперечный отступ периметра дальше порога от оси параллельной стены не делается. Грань размера дальше порога от линии не берётся. Склейку ограничивают попутные и встречные пороги.") { Summary = "Максимальный поперечный отступ от оси параллельной стены для периметра и граней размера." },

        new(nameof(DimensionThresholds.TextLineMinNeighborLengthMm), "Текст на линии: мин. длина соседа", Mm, [DimStep.Creation], "Одиночный короткий между длинными ищет на линии только при соседе не короче порога и только к большему соседу. Иначе — сразу ряды.") { Summary = "Минимальная длина соседа, при которой текст короткого сегмента сначала ищет место на линии." },
        new(nameof(DimensionThresholds.TextStackMaxAlongShiftMm), "Столбик текста: макс. сдвиг вдоль", Mm, [DimStep.Creation], "Максимальное расстояние вдоль размерной линии от штатного положения подписи до текста, к которому ставится столбик. Дальше порога подпись не объединяется в столбик, а ищет самостоятельное место.") { Summary = "Предельный сдвиг подписи вдоль линии при установке в столбик." },
    ];
}
