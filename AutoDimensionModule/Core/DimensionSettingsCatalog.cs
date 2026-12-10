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

internal enum StageSection
{
    Perimeter,
    Rooms,
    Processing,
    Output,
}

// One description per stage: Number is the display number, LayerName the Revit line style (former names are retained for cleanup), Optional = the user can switch the stage off.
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
        if (TryParse(text, out value))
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
    private const string RoomOffsetBaseNote = "База вдоль нормали внутрь комнаты. На склейке 11 та же пара значений — жёсткий запрет для оси: от грани параллельной стены и грани колонны не ближе правой/нижней базы (500) впереди по нормали сдвига или со стороны текста (слева от вертикальной, сверху от горизонтальной) и левой/верхней (250) позади с не-текстовой стороны.";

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
            "Находит внешний контур здания. В углах контура определяет стены и колонны, к которым будут привязаны размеры."),
        new(DimStep.Perim, 2, "Линия периметра", "perimeter", DimLineStyles.Perim, StageSection.Perimeter, StageGroup.Fixed,
            "Размещает размерную линию снаружи контура здания."),
        new(DimStep.Faces, 3, "Кэш граней стен", "faces", DimLineStyles.Faces, StageSection.Perimeter, StageGroup.Preparation,
            "Собирает боковые грани и грани тел стен до обработки помещений. Подробности отладки записываются в журнал.", JournalOnly: true),
        new(DimStep.Finish, 4, "Границы помещений", "room bounds", DimLineStyles.Finish, StageSection.Rooms, StageGroup.Fixed,
            "Для каждого помещения определяет чистовую границу и связанные с ней элементы. Видимость линий этого этапа настраивается отдельно."),
        new(DimStep.Weight, 6, "Отсев по весу", "weight filter", DimLineStyles.Weight, StageSection.Rooms, StageGroup.Room,
            "Удаляет линии короче минимальной длины для их типа. Линии невидимых элементов пропускаются."),
        new(DimStep.Offset, 7, "Сдвиг внутрь помещения", "room offset", DimLineStyles.Offset, StageSection.Rooms, StageGroup.Room,
            "Смещает линии внутрь помещения. Дополнительный сдвиг зависит от длины линии, расстояния до стены, площади помещения и типа границы."),
        new(DimStep.RoomMerge, 8, "Склейка линий помещения", "room merge", DimLineStyles.RoomMerge, StageSection.Rooms, StageGroup.Room,
            "Объединяет линии одного помещения, если они направлены одинаково, лежат на одной оси в пределах допуска и перекрываются, соприкасаются или разделены допустимым зазором."),
        new(DimStep.Extend, 10, "Дотягивание концов", "end extend", DimLineStyles.Extend, StageSection.Processing, StageGroup.Plan,
            "Продлевает концы линий помещений до подходящей стены. Для границ проёмов и кладки может использовать координационную ось. Пересекаемые стены учитываются в привязках.", Optional: true),
        new(DimStep.SmallRoom, 9, "Отбор дублей линий", "line selection", DimLineStyles.SmallRoom, StageSection.Processing, StageGroup.Room,
            "Обрабатывает пары и концы линий в малых помещениях, переносит привязки к параллельным стенам и удаляет повторяющиеся линии по общим граням. Флажок этапа управляет только удалением повторов. При равном приоритете обе линии остаются. Удаление повторов работает при выключенной отладке.", Optional: true),
        new(DimStep.CrossMerge, 11, "Склейка по всему плану", "cross merge", DimLineStyles.CrossMerge, StageSection.Processing, StageGroup.Plan,
            "Объединяет подходящие линии по всему плану. Для каждой пары сравнивает ось посередине, ось исходной линии и допустимый сдвиг. Выбирает вариант с наибольшей оценкой.", Optional: true),
        new(DimStep.Dimensions, 12, "Отбор граней и склейка", "dimensions", DimLineStyles.References, StageSection.Processing, StageGroup.Fixed,
            "Сначала объединяет параллельные цепочки с общими гранями. Если объединение невозможно, проверяет, можно ли удалить повторяющуюся крайнюю привязку без потери измерений.", Optional: true),
        new(DimStep.CornerJoin, 5, "Сшивка углов", "corner join", DimLineStyles.CornerJoin, StageSection.Rooms, StageGroup.Room,
            "Соединяет близкие концы непараллельных линий одного помещения. Учитывает допуски по углу, зазору и минимальной длине."),
        new(DimStep.Planning, 13, "Размещение размерных линий", "placement", DimLineStyles.Planning, StageSection.Processing, StageGroup.Fixed,
            "Сдвигает размерные линии поперёк их осей, чтобы уменьшить наложения текста. Сохраняет привязки, измерения и допустимые зазоры. Без улучшения оставляет исходное положение.", Optional: true),
        new(DimStep.Creation, 14, "Создание размеров и раскладка текста", "create dimensions", DimLineStyles.Text, StageSection.Output, StageGroup.Fixed,
            "Создаёт размеры по подготовленным привязкам и размещает подписи так, чтобы уменьшить наложения. При отладке показывает рамки текста и записывает подробности в журнал."),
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
        new(nameof(DimensionThresholds.PerimeterGridMarginMm), "Запас сетки за периметром", Mm, [DimStep.Contour], "Ширина полосы расчётной сетки за пределами здания."),
        new(nameof(DimensionThresholds.PerimeterGridCellMm), "Размер ячейки расчётной сетки", Mm, [DimStep.Contour], "Меньше — точнее контур, но дольше заливка.") { Min = 10 },
        new(nameof(DimensionThresholds.PerimeterMinFacadeLengthMm), "Мин. длина фасадного участка", Mm, [DimStep.Contour], "Короче порога участок не считается фасадом."),
        new(nameof(DimensionThresholds.PerimeterFacadeMaxWythes), "Слоёв фасадного пакета", Count, [DimStep.Contour], "Обшивка, утеплитель и конструктивные слои, включая внешний контур.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PerimeterBearingWallMinMm), "Толщина несущей стены", Mm, [DimStep.Contour], "Стена не тоньше порога — несущая: утеплитель берётся только снаружи от неё, слои и стены внутри здания периметр не берёт.") { Summary = "Стена этой толщины или толще считается несущей; утеплитель учитывается только снаружи." },
        new(nameof(DimensionThresholds.PerimeterSlabMinThicknessMm), "Толщина плиты периметра", Mm, [DimStep.Contour], "Перекрытие толще порога на уровне вида закрывает разрывы контура своим краем, если стены его не замкнули."),
        new(nameof(DimensionThresholds.PerimeterSlabMinAreaM2), "Площадь плиты периметра", M2, [DimStep.Contour], "Перекрытие меньшей площади для закрытия разрывов контура не берётся. Ровно порог берётся."),
        new(nameof(DimensionThresholds.PerimeterSlabCoverMm), "Стена у края плиты", Mm, [DimStep.Contour], "Параллельная стена ближе порога закрывает край плиты; открытый остаток края закрывает разрыв контура. Открытый конец края у угла берётся, только если длиннее порога.") { Summary = "Расстояние, на котором стена считается идущей вдоль края плиты." },
        new(nameof(DimensionThresholds.PerimeterContourGuideMinWidthMm), "Мин. толщина стены контура", Mm, [DimStep.Contour], "Контур — наружная грань самой крайней наружу стены не тоньше порога. Тоньше (обшивка) грань не задаёт и выравнивается по стене.") { Summary = "Минимальная толщина стены, чья наружная грань задаёт контур здания." },
        new(nameof(DimensionThresholds.PerimeterContourGuideMinLengthMm), "Мин. длина крайней стены контура", Mm, [DimStep.Contour], "Крайняя наружу стена задаёт грань, если не короче порога. Все короче — грань самой длинной."),
        new(nameof(DimensionThresholds.ContourCollinearPerpMm), "Допуск коллинеарности", Mm, [DimStep.Contour, DimStep.RoomMerge], "Поперечное смещение, при котором участки считаются одной осью. Контур — коллинеарные стороны. Объединение линий помещения учитывает поперечное расстояние в целых миллиметрах и зазор между торцами, ровно порог берётся, ось — крайняя по нормали сдвига, вес порог не меняет.") { Summary = "Допуск смещения участков от общей оси; в помещении также ограничивает зазор между торцами." },
        new(nameof(DimensionThresholds.CollinearGapMm), "Зазор склейки вдоль оси", Mm, [DimStep.Contour, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Dimensions], "Допустимый зазор вдоль оси. Перекрытие (зазор < 0) склеивается, вес не влияет. Вложение при склейке: выступ торца короткой за длинную — тот же допуск. На 09: склейка торцами и совпадение концов пары — каждый конец в пределах допуска.") { Summary = "Максимальный зазор вдоль оси, при котором линии можно склеить." },
        new(nameof(DimensionThresholds.ReachToWallMaxMm), "Макс. дотяг до стены", Mm, [DimStep.Contour, DimStep.Extend], "Дальше порога линия до стены не тянется. Контур — луч до соседнего участка. Дотягивание концов — до оси стены. Ровно порог берётся.") { Summary = "Максимальное расстояние, на которое конец линии тянется к стене." },
        new(nameof(DimensionThresholds.ContourFacadeExtendMaxMm), "Макс. удлинение фасада", Mm, [DimStep.Contour], "Предел дотяга фасадного участка при сшивке."),
        new(nameof(DimensionThresholds.ContourMinTurnSin), "Мин. синус поворота", Share, [DimStep.Contour], "Меньший поворот контура считается прямым продолжением.") { Max = 1 },
        new(nameof(DimensionThresholds.ContourParallelStubMaxDeg), "Макс. угол короткого участка", Deg, [DimStep.Contour], "Короткий параллельный участок с меньшим углом схлопывается.") { Max = 45 },
        new(nameof(DimensionThresholds.ColumnAxisMinAspectRatio), "Мин. вытянутость колонны", Times, [DimStep.Contour], "Отношение сторон, с которого у колонны есть ось.") { Min = 1 },
        new(nameof(DimensionThresholds.InsulationByWidthMaxMm), "Утеплитель: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "Вес стены: ≤ порога и не составная → утеплитель. Толще порога, если слой не задал вес: пустой параметр или «кладка» → кладка, «бетон» → вспомогательная линия.") { Summary = "Несоставная стена не толще этого значения считается утеплителем." },
        new(nameof(DimensionThresholds.InsulationLayersByWidthMaxMm), "Утеплитель из прослоек: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и ровно один слой-прослойка → утеплитель."),
        new(nameof(DimensionThresholds.BrickworkByWidthMaxMm), "Кладка: толщина до", Mm, [DimStep.Contour, DimStep.Finish], "≤ порога и слоёв ≥ 2 → кладка."),

        new(nameof(DimensionThresholds.PerimeterOffsetMm), "Смещение размерной линии периметра", Mm, [DimStep.Perim, DimStep.Dimensions], "Отступ наружу на шаге Периметр."),

        new(nameof(DimensionThresholds.ElementSearchMm), "Дальность поиска элемента", Mm, [DimStep.Finish, DimStep.Dimensions], "На этом расстоянии от точки или линии ищутся стена и колонна. Размер — ширина полосы вокруг линии. Раскладка текста — шаг пробы ближайшего помещения вдоль, если центр сегмента вне помещений.") { Min = 1, Summary = "Расстояние поиска стен, колонн и ближайшего помещения вокруг точки или линии." },
        new(nameof(DimensionThresholds.RoomSquareMm), "Квадрат поиска: помещения", Mm, [DimStep.Finish, DimStep.CornerJoin, DimStep.Extend], "Сторона квадрата пробы стены и колонны: середины частей границы, все углы на этапе сшивки и дотягивание концов.") { Min = 1 },
        new(nameof(DimensionThresholds.PerimeterSquareMm), "Квадрат поиска: периметр", Mm, [DimStep.Contour, DimStep.Dimensions], "Сторона квадрата пробы стены и колонны для периметрального контура: привязки в углу.") { Min = 1 },
        new(nameof(DimensionThresholds.IfcLoopGapMm), "Разрыв IFC-петли", Mm, [DimStep.Finish], "Больше порога — вставить ребро; меньше — коллинеарные на середину зазора."),
        new(nameof(DimensionThresholds.IfcLoopCollinearPerpMm), "Коллинеарность рёбер IFC", Mm, [DimStep.Finish], "Максимальное поперечное расстояние между соседними рёбрами для их объединения по одной оси."),
        new(nameof(DimensionThresholds.FinishCollinearMergeMm), "Склейка коллинеарных хорд", Mm, [DimStep.Finish], "Хорды одного помещения склеиваются, если поперечное расстояние и зазор вдоль оси не больше порога."),
        new(nameof(DimensionThresholds.RoomInteriorStepMm), "Шаг поиска точки внутри", Mm, [DimStep.Finish], "Шаг, с которым ищется точка внутри помещения.") { Min = 1 },
        new(nameof(DimensionThresholds.RoomPolygonProbeMm), "Отступ тестовой точки", Mm, [DimStep.Finish], "Смещение тестовой точки от границы помещения."),

        new(nameof(DimensionThresholds.InsulationMinLengthMm), "Мин. длина линии утеплителя", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),
        new(nameof(DimensionThresholds.RoomHoleMinLengthMm), "Мин. длина линии проёма", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),
        new(nameof(DimensionThresholds.BrickworkMinLengthMm), "Мин. длина линии кладки", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),
        new(nameof(DimensionThresholds.AuxiliaryMinLengthMm), "Мин. длина вспомогательной линии", Mm, [DimStep.Weight], "Короче порога снимается, равная остаётся."),

        new(nameof(DimensionThresholds.RoomOffsetBaseRightOrBelowMm), "Сдвиг внутрь помещения: правая / нижняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], RoomOffsetBaseNote) { Summary = "База сдвига внутрь комнаты; на склейке — мин. зазор до грани стены/колонны впереди или со стороны текста." },
        new(nameof(DimensionThresholds.RoomOffsetBaseLeftOrAboveMm), "Сдвиг внутрь помещения: левая / верхняя грань", Mm, [DimStep.Offset, DimStep.CrossMerge], RoomOffsetBaseNote) { Summary = "База сдвига внутрь комнаты; на склейке — мин. зазор до грани стены/колонны позади с не-текстовой стороны." },
        new(nameof(DimensionThresholds.RoomOffsetExtraAreaM2), "Доп. сдвиг внутрь помещения: площадь больше", M2, [DimStep.Offset], "Ровно порог доп. сдвига не даёт."),
        new(nameof(DimensionThresholds.RoomOffsetExtraMinGapMm), "Доп. сдвиг внутрь помещения: мин. зазор", Mm, [DimStep.Offset], "Зазор до оси стены (общий замер). Ровно порог доп. сдвиг даёт; меньше порога или стены нет — без него."),
        new(nameof(DimensionThresholds.RoomOffsetExtraGapShare), "Доп. сдвиг внутрь помещения: доля зазора", Share, [DimStep.Offset], "Доп. сдвиг = зазор × доля, округляется до 50 мм, не больше максимума.") { Max = 1, Summary = "Какую долю зазора до стены добавить к сдвигу." },
        new(nameof(DimensionThresholds.RoomOffsetExtraMaxMm), "Доп. сдвиг внутрь помещения: максимум", Mm, [DimStep.Offset], "Больше этого доп. сдвиг не бывает, даже при большом зазоре."),
        new(nameof(DimensionThresholds.RoomOffsetShortLineMm), "Порог короткой линии", Mm, [DimStep.Offset], "На 07 линия короче порога получает поправку к сдвигу. Ровно порог не считается короткой линией.") { Summary = "Верхняя граница длины для поправки к сдвигу на 07." },
        new(nameof(DimensionThresholds.RoomOffsetShortLineCorrectionMm), "Сдвиг внутрь помещения: поправка короткой линии", Mm, [DimStep.Offset], "Вычитается из сдвига оси, если линия короче порога."),
        new(nameof(DimensionThresholds.WallMinWidthMm), "Мин. толщина стены", Mm, [DimStep.Offset, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Extend], "Стены этой толщины и тоньше игнорируются на всех этапах: цели и квадрат цели дотягивания, пересекаемые отрезком перпендикулярные стены, зазор до оси, фильтр тонких стен, периметр, грани размера. Ровно порог игнорируется; витраж входит в зазор, только если виден на виде.") { Summary = "Стены этой толщины и тоньше не учитываются при построении размеров." },
        new(nameof(DimensionThresholds.WallStubMaxWidthMm), "Короткая стена: макс. толщина", Mm, [DimStep.Faces], "До outline видимых стен: стена толще мин. толщины и не толще этого значения может быть склеена с соосной стеной той же толщины (± допуск стыка, тип любой) встык. Короче стена (не длиннее макс. длины, без проёмов) исключается, длинная продлевается на неё. Модель не меняется.") { Summary = "Короткие стены до этой толщины склеиваются с соосной стеной той же толщины." },
        new(nameof(DimensionThresholds.WallStubMaxLengthMm), "Короткая стена: макс. длина", Mm, [DimStep.Faces], "Короткая стена склейки не длиннее этого значения; длиннее остаётся отдельной стеной.") { Summary = "Склеиваются только короткие стены не длиннее этого значения." },
        new(nameof(DimensionThresholds.WallStubJoinToleranceMm), "Короткая стена: допуск стыка", Mm, [DimStep.Faces], "Допуск соосности (смещение осей), стыка (зазор или нахлёст торцов) и разницы толщин при склейке короткой стены.") { Summary = "Допуск соосности и стыка при склейке коротких стен." },
        new(nameof(DimensionThresholds.AlongProbeStepMm), "Шаг проб вдоль линии", Mm, [DimStep.Finish, DimStep.Offset, DimStep.CrossMerge, DimStep.Dimensions], "Линия делится на равные части около этой длины. Границы помещений — квадрат в середине каждой части. Глубина — среднее расстояние по пробам в серединах частей, каждая до 10 000 мм. Для сдвига учитываются стены и другие размерные линии. Раскладка текста — даль пробы помещения вдоль: произведение множителя продольного поиска на этот порог, но не меньше шага поиска элементов.") { Min = 10, Summary = "Шаг проб при поиске границ, расчёте средней глубины и поиске места для текста." },

        new(nameof(DimensionThresholds.RoomCornerStitchMaxGapMm), "Сшивание угла: зазор торцов до", Mm, [DimStep.CornerJoin], "Торцы двух линий под углом сшивания не дальше порога сходятся в пересечение осей. Ровно порог берётся."),
        new(nameof(DimensionThresholds.RoomCornerStitchMinDeg), "Сшивание угла: угол от", Deg, [DimStep.CornerJoin], "Меньший угол между осями не меньше порога.") { Min = 1, Max = 90 },
        new(nameof(DimensionThresholds.RoomCornerStitchMaxDeg), "Сшивание угла: угол до", Deg, [DimStep.CornerJoin], "Меньший угол между осями не больше порога. Значение от 90° разрешает прямые углы.") { Max = 180 },

        new(nameof(DimensionThresholds.SmallRoomCollinearPerpMm), "Поперечный допуск поиска пар и повторов", Mm, [DimStep.SmallRoom], "Макс. поперечное расстояние для пар и склейки торцами и для отбора дублей на 09. По умолчанию 3000 мм включительно.") { Summary = "Общий поперечный допуск на этапе 09." },

        new(nameof(DimensionThresholds.MergeMaxPerpMm), "Поперечный допуск объединения пар", Mm, [DimStep.CrossMerge, DimStep.Dimensions], "Максимальное поперечное расстояние между осями линий для объединения в пару независимо от направления сдвига (по умолчанию 1500 мм; при общем помещении — ×2, при общей перпендикулярной стене — ×1,5).") { Summary = "Поперечный допуск склейки пар." },
        new(nameof(DimensionThresholds.OwnWallMaxMm), "Макс. от своей оси", Mm, [DimStep.RoomMerge, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Dimensions], "Свои стены — стены основных весов (кроме вспомогательных), к которым привязана линия. Ось дальше порога от хоть одной своей параллельной стены или ближайшего торца перпендикулярной стены (пересекающие стену размеры дают зазор 0) любой линии пары — пару не берём. Если свои параллельные стены лежат по обе стороны оси, расстояние между крайними параллельными стенами разных сторон (от стены до стены поперёк оси) также не должно превышать порог. Вспомогательные стены в расчёт своих стен не входят; если вспомогательная стена оказывается дальше порога от линии, её Id удаляется из списка линии, чтобы не ставить на неё размер. Действует единый предел 1500 мм как для попутных, так и для встречных нормалей. На 08, 11 и 12 это новая ось склейки; на 09 — ось победителя пары или склейки торцами и ось получателя при переносе привязок, а также проверка при передаче граней похожей проигравшей линии. Своих таких стен нет — пару берём. Проверка обязательна на всех этапах и при любом поперечном зазоре.") { Summary = "Макс. расстояние до своей стены (и между параллельными); вспомогательные дальше порога снимаются." },
        new(nameof(DimensionThresholds.CriticalDensityStepMm), "Критический шаг плотности", Mm, [DimStep.CrossMerge, DimStep.Dimensions], $"Проверяются ряды из одного или нескольких соседних размеров, до {DimensionReferenceDensity.MaxDimensionsInRow} в ряду. Ряд считается тесным, если средняя длина размера меньше порога, умноженного на число размеров в ряду. Эта настройка влияет на диагностику тесных размеров.") { Min = 1, Summary = "Порог тесноты размеров; влияет только на пометку о тесных размерах в журнале, на счёт линии не влияет." },
        new(nameof(DimensionThresholds.MeanDensityBestFacesPerMeter), "Лучшая средняя плотность", FacesPerMeter, [DimStep.CrossMerge], "Плотность граней на метр длины линии (число граней / длина в метрах), при которой или ниже которой коэффициент плотности даёт максимальный балл +1. По умолчанию 1.0 гр/м (1 грань на 1 метр).") { Min = 0, Summary = "Плотность граней на метр длины линии для максимального балла за плотность (+1)." },
        new(nameof(DimensionThresholds.MeanDensityWorstFacesPerMeter), "Худшая средняя плотность", FacesPerMeter, [DimStep.CrossMerge], "Плотность граней на метр длины линии (число граней / длина в метрах), при которой коэффициент плотности даёт минимальный балл −1. При плотности ≤ лучшей даётся +1, между ними линейно. По умолчанию 10.0 гр/м (1 грань на 100 мм).") { Min = 0.1, Summary = "Плотность граней на метр длины линии для минимального балла за плотность (−1)." },


        new(nameof(DimensionThresholds.PairOwnWallBestGapMm), "Свои стены: полный бонус до оси", Mm, [DimStep.CrossMerge], "Расстояние от окончательной оси склейки до самой дальней своей параллельной стены по привязкам линии (без вспомогательных стен; а если свои параллельные стены лежат по обе стороны оси — расстояние от стены до стены поперёк оси): до этого порога оценка связи со своими стенами равна 1. Своих параллельных стен нет, но есть свои перпендикулярные (не вспомогательные) — оценка связи со своими стенами равна 1. Иначе (стен нет, только вспомогательные или наклонные) — оценка связи со своими стенами равна 0.") { Summary = "Расстояние до дальней своей стены (или между стенами разных сторон), в пределах которого действует полный бонус." },
        new(nameof(DimensionThresholds.PairOwnWallPenaltyGapMm), "Свои стены: полный штраф до оси", Mm, [DimStep.CrossMerge], "От этого расстояния до самой дальней своей параллельной стены (без вспомогательных стен; или от стены до стены, если они по обе стороны оси) оценка связи со своими стенами равна −1; между порогами — линейно от 1 до −1. Если порог не больше порога бонуса, оценка сразу меняется с 1 на −1 при превышении порога бонуса.") { Summary = "Расстояние до дальней своей стены (или между стенами разных сторон), с которого действует полный штраф." },

        new(nameof(DimensionThresholds.ReachMaxMm), "Длина линии для продления до оси", Mm, [DimStep.Extend], "Каждый конец дотягивается независимо. Для линий проёмов (до 3000 мм) и кладки (до 1500 мм) учитывается координационная ось впереди у линий короче этого порога; ровно порог и длиннее конец до оси впереди не продлевается. Если стены впереди нет и пересекающая линию координационная ось ближе цели впереди или цели впереди нет, её идентификатор добавляется к линиям проёмов и кладки без удлинения и без ограничения расстояния. Линии других типов до координационных осей не продлеваются.") { Summary = "Максимальная длина линии, конец которой можно продлить до координационной оси." },
        new(nameof(DimensionThresholds.ReachPastWallMm), "За ось стены", Mm, [DimStep.Extend], "Конец заходит за ось взятой стены на эту величину."),

        new(nameof(DimensionThresholds.MergeLineMinScore), "Мин. счёт линии", Points, [DimStep.CrossMerge, DimStep.Dimensions], "Счёт готовой линии должен быть не ниже настроенного минимума. На 11 выбирается склейка с большей суммой счёта линии и пары. На 12 при склейке счёт должен также быть строго больше 1, а полный счёт — не ниже среднего исходных линий. По умолчанию 0, максимум 3.") { Min = 0, Max = 3, LegacyMax = 5, Summary = "Минимальный счёт готовой линии. На 12 он также должен быть строго больше 1." },
        new(nameof(DimensionThresholds.MergePairMinScore), "Мин. счёт пары", Points, [DimStep.CrossMerge, DimStep.Dimensions], "Оценка пары учитывает девять признаков, в том числе общие привязки, положение в помещениях и зазор между концами. По умолчанию минимум 0, максимум 3. На 11 ровно порог проходит. На 12 при склейке счёт должен также быть строго больше 1. Сначала проверяется ближайшая пара, при равной дистанции — пара с большим счётом.") { Min = 0, Max = 3, LegacyMax = 13, Summary = "Минимальный счёт исходной пары. На 12 он также должен быть строго больше 1." },
        new(nameof(DimensionThresholds.CommonEndTouchMm), "Касание торцов", Mm, [DimStep.CrossMerge, DimStep.Dimensions], "Единый допуск стыка концов для этапов 11 и 12: если у почти-параллельной пары линий зазор между ближайшими концами вдоль оси не больше допуска, линии считаются общей геометрической гранью, и оценка общих привязок на этапе 11 получает максимум (+1); на 12 тот же зазор — запасной признак пары-кандидата без общей грани. Ровно порог берётся; зазор пишется в журнале расчёта общих привязок.") { Min = 0, Max = 3000, Summary = "Допустимый зазор между концами линий для учёта общей привязки на этапе 11 и выбора пары на этапе 12." },
        new(nameof(DimensionThresholds.DimLineScoreTieShare), "Ничья по счёту", Share, [DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Dimensions, DimStep.Planning], "Счета ближе порога к лучшему в группе считаются равными. В отборе дублей тогда предпочтительна нормаль к центру плана, а для больших помещений — к центру помещения. При одинаковом приоритете обе линии остаются. В склейке и отборе общих граней направление к центру участвует после основных критериев. В размещении при равных ходах разных линий сначала двигается линия с худшим счётом, затем менее приоритетная по направлению. Нулевой порог оставляет только точные ничьи.") { Max = 1, Summary = "Допуск ничьей по счёту для отбора, склейки, общих граней и размещения." },
        new(nameof(DimensionThresholds.SimilarLineLengthMm), "Похожие линии: Δдлины", Mm, [DimStep.SmallRoom], "Максимальная разница длин пары для выбора победителя. Ровно порог берётся.") { Min = 0 },
        new(nameof(DimensionThresholds.SimilarLineEndMm), "Похожие линии: Δконца", Mm, [DimStep.SmallRoom], "Максимальная разница начал и концов вдоль общей оси. Ровно порог берётся.") { Min = 0 },

        new(nameof(DimensionThresholds.DimensionLineOverhangMm), "Вынос размерной линии", Mm, [DimStep.Creation], "Каждый конец удлиняется перед созданием размера."),
        new(nameof(DimensionThresholds.PlanAxisRows), "Шагов сдвига линии", Count, [DimStep.Planning], "Ось пробуется в обе стороны шагами по 250 мм. Предел 1000 мм ограничивает перебор четырьмя шагами в каждую сторону. Ноль сохраняет ось для основного поиска. Шаг не зависит от размера текста.") { Min = 0, Integer = true, Summary = "Число шагов по 250 мм в каждую сторону, до 1000 мм от исходной оси." },
        new(nameof(DimensionThresholds.PlanMaxChainProbes), "Проб на линию", Count, [DimStep.Planning], "Новых положений на линию в поиске; лимит общий для всех линий, парный ход тратит пробы обеих.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.PlanMaxSimulations), "Предел раскладок на вид", Count, [DimStep.Planning], "Защитный общий предел раскладок текста на поиск; исчерпан — сохраняется лучший найденный план.") { Min = 1, Integer = true },
        new(nameof(DimensionThresholds.CrossesToleranceMm), "Допуск выхода за пересекаемую грань", Mm, [DimStep.Planning], "Ось может уйти за край элемента, грань которого она пересекала, не дальше порога; дальше ход отвергается.") { Min = 0 },
        new(nameof(DimensionThresholds.RetainedLineMinLengthMm), "Мин. длина остатка линии", Mm, [DimStep.Dimensions], "После укорочения остаток линии короче порога удаляется; ровно порог сохраняется.") { Min = 0 },
        new(nameof(DimensionThresholds.EdgeGridSegmentMaxMm), "Макс. длина сегмента у крайней оси", Mm, [DimStep.Dimensions], "Привязка к крайней оси удаляется, если соседний сегмент длиннее порога или в нём не помещается текст.") { Min = 0 },
        new(nameof(DimensionThresholds.HandOffCoverToleranceMm), "Допуск покрытия при переносе привязок", Mm, [DimStep.SmallRoom], "Линия-получатель считается покрывающей, если не дотягивает до края отдающей линии не больше допуска.") { Summary = "Допуск, на который линия-получатель может не доходить до краёв отдающей линии при переносе привязок параллельных стен." },
        new(nameof(DimensionThresholds.ParallelWallAxisMaxMm),"Макс. от оси параллельной стены", Mm, [DimStep.Perim, DimStep.Dimensions], "Поперечный отступ периметра дальше порога от оси параллельной стены не делается. Грань размера дальше порога от линии не берётся. Склейку ограничивают попутные и встречные пороги.") { Summary = "Максимальный поперечный отступ от оси параллельной стены для периметра и граней размера." },

        new(nameof(DimensionThresholds.TextLineMinNeighborLengthMm), "Текст на линии: мин. длина соседа", Mm, [DimStep.Creation], "Одиночный короткий между длинными ищет на линии только при соседе не короче порога и только к большему соседу. Иначе — сразу ряды.") { Summary = "Минимальная длина соседа, при которой текст короткого сегмента сначала ищет место на линии." },
    ];
}
