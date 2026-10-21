using CommonUtils.FileSystem;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace AutoDimensionModule.Core;

internal readonly record struct DimStepState(DimStep Step, bool Enabled);

/// <summary>
/// Порядок и включение шагов плана и комнаты, видимость слоёв и <see cref="DimensionThresholds"/>.
/// AutoDimensionAlgorithm.xml хранит отличия от умолчаний. Исключение — корневой DimensionsCategory: он пишется всегда. Запись через временный файл.
/// </summary>
internal sealed class DimensionAlgorithmSettings
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "AutoDimensionAlgorithm.xml");

    private const string RootName = "AutoDimensionAlgorithm";

    private const string PairScoreVersion = "1";

    // 2 — счёт результата из трёх коэффициентов (Unique ушёл в пару): старый MergeResultMinScore заменяется новым умолчанием.
    private const string ResultScoreVersion = "2";

    // 3 — счёт линии из девяти коэффициентов (WallFit разделён, Proportion Length TextMargin перестали быть отдельной порцией):
    // старые MergeLineMinScore и MergeMinScore заменяются новыми умолчаниями.
    private const string LineScoreVersion = "3";

    private const string RoomScope = "Room";

    private static readonly Dictionary<string, PropertyInfo> _properties = typeof(DimensionThresholds)
        .GetProperties(BindingFlags.Public | BindingFlags.Static)
        .ToDictionary(static property => property.Name, StringComparer.Ordinal);

    private static readonly Dictionary<string, ThresholdInfo> _infos = DimensionSettingsCatalog.Items
        .ToDictionary(static info => info.Name, StringComparer.Ordinal);

    // Снимок до первого Apply: статика класса ещё видит значения из кода.
    private static readonly Dictionary<string, double> _defaults = ReadThresholds();

    public List<DimStepState> Steps { get; }

    internal static bool CanReorderSteps =>
#if DEBUG
        true;
#else
        false;
#endif

    public Dictionary<string, double> Values { get; }

    // Видимость слоёв после прогона. Категория «Размеры» — отдельно, в DimensionsCategoryShown.
    public Dictionary<DimStep, bool> Shown { get; }

    public Dictionary<DimStep, bool> DebugEnabled { get; } = Enum.GetValues(typeof(DimStep))
        .Cast<DimStep>()
        .ToDictionary(static step => step, static _ => false);

    public bool AnyDebugEnabled => AnyDebug(DebugEnabled.Values);

    // Одно правило для Core и окна: «Помещения» доступны, пока включена отладка хотя бы одного этапа.
    internal static bool AnyDebug(IEnumerable<bool> stageFlags) => stageFlags.Any(static enabled => enabled);

    // Категория «Помещения» после прогона и при «Применить». Не связана со слоем этапа 04 (Shown[Finish]).
    public bool RoomCategoryShown { get; set; }

    // Категория «Размеры» после прогона и при «Применить». Отдельно от слоя этапа 13 (Shown[Dimensions]).
    public bool DimensionsCategoryShown { get; set; }

    public bool LineSelectionEnabled { get; set; } = true;

    // План размещения осей перед 13 (Docs/AutoDimension-Planning.md). Выключен — конвейер как раньше; в XML пишется только включённый.
    public bool PlanningEnabled { get; set; }

    internal bool IsEnabled(DimStep step) => step switch
    {
        DimStep.DupRef => LineSelectionEnabled,
        DimStep.Analysis => AnalysisEnabled,
        _ => Steps.All(state => state.Step != step || state.Enabled),
    };

    // Отчёт в AutoDimensionAnalysis.md после раскладки. В файл не пишется: включает пользователь
    // в Settings, держится до закрытия Revit (AnalysisThisSession).
    public bool AnalysisEnabled { get; set; } = AnalysisThisSession;

    // Флажок «Анализ» из Settings на эту сессию Revit. Любые настройки (файл, умолчание, сброс) начинают с него.
    public static bool AnalysisThisSession { get; set; }

    public string HorizontalTypeName { get; set; } = string.Empty;

    public string VerticalTypeName { get; set; } = string.Empty;

    internal static int IndexOfName(string[] typeNames, string? savedName)
        => string.IsNullOrEmpty(savedName) ? 0 : Math.Max(0, Array.IndexOf(typeNames, savedName));

    private DimensionAlgorithmSettings(List<DimStepState> steps, Dictionary<string, double> values, Dictionary<DimStep, bool> shown)
    {
        Steps = steps;
        Values = values;
        Shown = shown;
    }

    internal static bool CanShowLayer(DimStep step, bool debugEnabled)
        => !DimensionSettingsCatalog.IsJournalOnly(step)
            && debugEnabled;

    // null shown — всё видно (как DimLineJournal без Bind). Нет ключа — скрыт.
    internal static bool LayerShown(IReadOnlyDictionary<DimStep, bool>? shown, DimStep step)
        => shown is null || (shown.TryGetValue(step, out bool value) && value);

    public static DimensionAlgorithmSettings CreateDefault()
    {
        return new DimensionAlgorithmSettings(
            DefaultSteps(),
            new Dictionary<string, double>(_defaults, StringComparer.Ordinal),
            DefaultShown());
    }

    public static double DefaultOf(string name) => _defaults[name];

    // Тернарник с double боксится в double: SetValue не запишет int.
    internal static object TypedValue(Type type, double value)
        => type == typeof(int) ? (int)Math.Round(value) : (object)value;

    public IEnumerable<DimStepState> StepsOf(StageGroup group)
        => Steps.Where(state => DimensionSettingsCatalog.Stage(state.Step).Group == group);

    public void Apply()
    {
        foreach (KeyValuePair<string, double> pair in Values)
        {
            PropertyInfo property = _properties[pair.Key];
            property.SetValue(null, TypedValue(property.PropertyType, pair.Value));
        }
    }

    // Нет файла или битый XML — умолчания. Чужие и недопустимые значения пропускаются.
    public static DimensionAlgorithmSettings Load(string path)
    {
        DimensionAlgorithmSettings settings = CreateDefault();
        XElement? root = TryReadRoot(path);
        if (root is null || root.Name.LocalName != RootName)
        {
            return settings;
        }

        foreach (XElement element in root.Element("Thresholds")?.Elements("Threshold") ?? [])
        {
            string name = (string?)element.Attribute("Name") ?? string.Empty;
            // Старый порог ограничивал сумму пары и результата; для отдельной пары берём новое умолчание.
            if (name == nameof(DimensionThresholds.MergePairMinScore)
                && (string?)root.Attribute(nameof(PairScoreVersion)) != PairScoreVersion)
            {
                continue;
            }

            if (name == nameof(DimensionThresholds.MergeResultMinScore)
                && (string?)root.Attribute(nameof(ResultScoreVersion)) != ResultScoreVersion)
            {
                continue;
            }

            // Счёт линии стал из девяти коэффициентов: старые значения порогов считают другую шкалу.
            if ((name == nameof(DimensionThresholds.MergeLineMinScore) || name == nameof(DimensionThresholds.MergeMinScore))
                && (string?)root.Attribute(nameof(LineScoreVersion)) != LineScoreVersion)
            {
                continue;
            }

            string text = (string?)element.Attribute("Value") ?? string.Empty;
            if (_infos.TryGetValue(name, out ThresholdInfo? info) && info.TryLoad(text, out double value))
            {
                settings.Values[name] = value;
            }
        }

        List<DimStepState>? steps = ReadSteps(root.Element("Steps"));
        if (steps is not null)
        {
            settings.Steps.Clear();
            settings.Steps.AddRange(steps);
        }

        ReadShown(root.Element("Shown"), settings);
        ReadDebug(root.Element("Debug"), settings);
        settings.LineSelectionEnabled = root.Element(nameof(DimStep.DupRef)) is not { } selection || FlagOn(selection, "Enabled");
        settings.PlanningEnabled = root.Element(PlanningElement) is { } planning && FlagOn(planning, "Enabled");
        // Старый файл без своего элемента: категория «Размеры» была привязана к слою этапа 12, видимому только при его отладке.
        settings.DimensionsCategoryShown = root.Element("DimensionsCategory") is { } dimensionsCategory
            ? FlagOn(dimensionsCategory)
            : settings.Shown[DimStep.Dimensions] && settings.DebugEnabled[DimStep.Dimensions];
        settings.NormalizeVisibility();
        settings.HorizontalTypeName = root.Element("HorizontalType")?.Value ?? string.Empty;
        settings.VerticalTypeName = root.Element("VerticalType")?.Value ?? string.Empty;

        return settings;
    }

    public bool TrySave(string path)
    {
        NormalizeVisibility();
        var steps = new XElement("Steps");
        foreach (DimStepState state in Steps)
        {
            var step = new XElement("Step", new XAttribute("Name", state.Step), new XAttribute("Enabled", state.Enabled));
            if (state.Step == DimStep.Extend)
            {
                step.Add(new XAttribute("Scope", RoomScope));
            }
            steps.Add(step);
        }

        var thresholds = new XElement("Thresholds");
        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            double value = Values[info.Name];
            if (value != _defaults[info.Name])
            {
                thresholds.Add(new XElement("Threshold", new XAttribute("Name", info.Name), new XAttribute("Value", ThresholdInfo.Format(value))));
            }
        }

        var shown = new XElement("Shown");
        foreach (KeyValuePair<DimStep, bool> pair in Shown)
        {
            if (!pair.Value)
            {
                continue;
            }

            shown.Add(new XElement("Layer", new XAttribute("Name", pair.Key), new XAttribute("Value", pair.Value)));
        }

        var debug = new XElement("Debug");
        foreach (KeyValuePair<DimStep, bool> pair in DebugEnabled)
        {
            if (pair.Value)
            {
                debug.Add(new XElement("Step", new XAttribute("Name", pair.Key), new XAttribute("Value", true)));
            }
        }

        if (RoomCategoryShown)
        {
            shown.Add(new XElement("RoomCategory", new XAttribute("Value", true)));
        }

        // Порядок по умолчанию не пишется: файл без <Steps> берёт будущее умолчание.
        var root = new XElement(RootName, new XAttribute(nameof(PairScoreVersion), PairScoreVersion), new XAttribute(nameof(ResultScoreVersion), ResultScoreVersion), new XAttribute(nameof(LineScoreVersion), LineScoreVersion));
        if (!LineSelectionEnabled)
        {
            root.Add(new XElement(nameof(DimStep.DupRef), new XAttribute("Enabled", false)));
        }
        if (PlanningEnabled)
        {
            root.Add(new XElement(PlanningElement, new XAttribute("Enabled", true)));
        }
        if (!Steps.SequenceEqual(DefaultSteps()))
        {
            root.Add(steps);
        }

        root.Add(thresholds);
        if (debug.HasElements)
        {
            root.Add(debug);
        }

        if (shown.HasElements)
        {
            root.Add(shown);
        }

        // Всегда пишется: отсутствие элемента означает старый файл, где категория шла за слоем этапа 12.
        root.Add(new XElement("DimensionsCategory", new XAttribute("Value", DimensionsCategoryShown)));

        if (!string.IsNullOrEmpty(HorizontalTypeName) && !string.IsNullOrEmpty(VerticalTypeName))
        {
            root.Add(new XElement("HorizontalType", HorizontalTypeName));
            root.Add(new XElement("VerticalType", VerticalTypeName));
        }

        var document = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        string temp = path + ".tmp";
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = DirectoryLocator.EnsureCreated(directory);
            }

            document.Save(temp);
            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            TryDelete(temp);
            return false;
        }
    }

    private static DimStep[] DefaultOrder() => [.. DimensionSettingsCatalog.PreparationSteps, .. DimensionSettingsCatalog.RoomSteps, .. DimensionSettingsCatalog.PlanSteps];

    private static List<DimStepState> DefaultSteps() => [.. DefaultOrder().Select(static step => new DimStepState(step, Enabled: true))];

    private static Dictionary<DimStep, bool> DefaultShown()
        => Enum.GetValues(typeof(DimStep)).Cast<DimStep>().ToDictionary(static step => step, static _ => false);

    private void NormalizeVisibility()
    {
        foreach (DimStep step in DebugEnabled.Keys.ToArray())
        {
            DebugEnabled[step] &= IsEnabled(step);
        }
        var categories = DimensionVisibility.Categories(DebugEnabled.Values, RoomCategoryShown, DimensionsCategoryShown);
        RoomCategoryShown = categories.Rooms;
        DimensionsCategoryShown = categories.Dimensions;

        foreach (DimStep step in Shown.Keys.ToArray())
        {
            bool debugEnabled = DebugEnabled.TryGetValue(step, out bool enabled) && enabled;
            Shown[step] = new DimensionVisibility(step, debugEnabled, Shown[step]).Shown;
        }
    }

    private static void ReadDebug(XElement? debug, DimensionAlgorithmSettings settings)
    {
        foreach (XElement element in debug?.Elements("Step") ?? [])
        {
            string name = (string?)element.Attribute("Name") ?? string.Empty;
            if (name == "Winner")
            {
                name = nameof(DimStep.DupRef);
            }
            if (Enum.TryParse(name, out DimStep step) && settings.DebugEnabled.ContainsKey(step))
            {
                settings.DebugEnabled[step] = FlagOn(element)
                    || (step == DimStep.DupRef && settings.DebugEnabled[step]);
            }
        }
    }

    private static void ReadShown(XElement? element, DimensionAlgorithmSettings settings)
    {
        if (element is null)
        {
            return;
        }

        foreach (XElement layer in element.Elements("Layer"))
        {
            string raw = (string?)layer.Attribute("Name") ?? string.Empty;
            if (raw == "Winner")
            {
                raw = nameof(DimStep.DupRef);
            }
            if (Enum.TryParse(raw, out DimStep step) && settings.Shown.ContainsKey(step))
            {
                settings.Shown[step] = FlagOn(layer)
                    || (step == DimStep.DupRef && settings.Shown[step]);
            }
        }

        XElement? roomCategory = element.Element("RoomCategory");
        settings.RoomCategoryShown = roomCategory is not null && FlagOn(roomCategory);
    }

    private const string PlanningElement = "Planning";

    private static bool FlagOn(XElement element, string attribute = "Value")
        => !string.Equals((string?)element.Attribute(attribute), "false", StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static Dictionary<string, double> ReadThresholds()
        => DimensionSettingsCatalog.Items.ToDictionary(
            static info => info.Name,
            static info => Convert.ToDouble(_properties[info.Name].GetValue(null), CultureInfo.InvariantCulture),
            StringComparer.Ordinal);

    private static XElement? TryReadRoot(string path)
    {
        try
        {
            return XDocument.Load(path, LoadOptions.None).Root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }

    // Неизвестное имя пропускается. Нет шага — включённым, рядом с сохранёнными соседями по порядку по умолчанию.
    // Подготовка остаётся перед комнатой, комната — перед планом.
    private static List<DimStepState>? ReadSteps(XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        var read = new List<DimStepState>();
        foreach (XElement stepElement in element.Elements("Step"))
        {
            string name = (string?)stepElement.Attribute("Name") ?? string.Empty;
            if (Enum.TryParse(name, out DimStep step)
                && DimensionSettingsCatalog.IsMovable(step)
                && read.All(state => state.Step != step))
            {
                // Подготовка граней и этапы комнаты всегда включены, в том числе в старом XML.
                read.Add(new DimStepState(step, FlagOn(stepElement, "Enabled") || step == DimStep.Faces || DimensionSettingsCatalog.IsRoomStep(step)));
            }
        }

        bool extendWasOnPlan = element.Elements("Step").Any(static step =>
            (string?)step.Attribute("Name") == nameof(DimStep.Extend)
            && (string?)step.Attribute("Scope") != RoomScope);

        DimStep[] order = DefaultOrder();
        for (int i = 0; i < order.Length; i++)
        {
            DimStep step = order[i];
            if (read.Any(state => state.Step == step))
            {
                continue;
            }

            // Сразу после своего предшественника по умолчанию (он уже есть: порядок идёт слева направо), у первого — в начало.
            // В переставленном порядке новый шаг остаётся рядом с соседом своей группы.
            int at = i == 0 ? 0 : read.FindIndex(state => state.Step == order[i - 1]) + 1;
            if (step == DimStep.CornerJoin)
            {
                int firstRoom = read.FindIndex(static state => DimensionSettingsCatalog.IsRoomStep(state.Step));
                if (firstRoom >= 0)
                {
                    at = firstRoom;
                }
            }
            read.Insert(at, new DimStepState(step, Enabled: true));
        }

        // Старый шаг плана переносится перед проходом пар. Это этап комнаты, поэтому включён всегда.
        if (extendWasOnPlan)
        {
            int at = read.FindIndex(static state => state.Step == DimStep.Extend);
            DimStepState extend = read[at];
            read.RemoveAt(at);
            read.Insert(read.FindIndex(static state => state.Step == DimStep.SmallRoom), extend);
        }

        if (!CanReorderSteps)
        {
            return [.. order.Select(step => read.Single(state => state.Step == step))];
        }

        return
        [
            .. read.Where(static state => DimensionSettingsCatalog.Stage(state.Step).Group == StageGroup.Preparation),
            .. read.Where(static state => DimensionSettingsCatalog.IsRoomStep(state.Step)),
            .. read.Where(static state => DimensionSettingsCatalog.Stage(state.Step).Group == StageGroup.Plan),
        ];
    }
}
