using CommonUtils.FileSystem;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace AutoDimensionModule.Core;

internal readonly record struct DimStepState(DimStep Step, bool Enabled);

/// <summary>
/// Порядок и включение шагов плана и комнаты, видимость слоёв и <see cref="DimensionThresholds"/>.
/// AutoDimensionAlgorithm.xml хранит только отличия от умолчаний; запись через временный файл.
/// </summary>
internal sealed class DimensionAlgorithmSettings
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "AutoDimensionAlgorithm.xml");

    private const string RootName = "AutoDimensionAlgorithm";

    private static readonly Dictionary<string, PropertyInfo> _properties = typeof(DimensionThresholds)
        .GetProperties(BindingFlags.Public | BindingFlags.Static)
        .ToDictionary(static property => property.Name, StringComparer.Ordinal);

    private static readonly Dictionary<string, ThresholdInfo> _infos = DimensionSettingsCatalog.Items
        .ToDictionary(static info => info.Name, StringComparer.Ordinal);

    // Снимок до первого Apply: статика класса ещё видит значения из кода.
    private static readonly Dictionary<string, double> _defaults = ReadThresholds();

    public List<DimStepState> Steps { get; }

    public Dictionary<string, double> Values { get; }

    // Видимость после прогона: слой шага и «Размеры».
    public Dictionary<DimStep, bool> Shown { get; }

    public Dictionary<DimStep, bool> DebugEnabled { get; } = Enum.GetValues(typeof(DimStep))
        .Cast<DimStep>()
        .Where(static step => step != DimStep.Analysis)
        .ToDictionary(static step => step, static _ => false);

    public bool AnyDebugEnabled => DebugEnabled.Values.Any(static enabled => enabled);

    // Категория «Помещения» после прогона и при «Применить». Не связана со слоем этапа 03 (Shown[Finish]).
    public bool RoomCategoryShown { get; set; }

    // Отчёт в AutoDimensionAnalysis.md после раскладки. В файл не пишется: включает пользователь
    // в Settings, держится до закрытия Revit (AnalysisThisSession).
    public bool AnalysisEnabled { get; set; } = AnalysisThisSession;

    // Флажок «Анализ» из Settings на эту сессию Revit. Любые настройки (файл, умолчание, сброс) начинают с него.
    public static bool AnalysisThisSession { get; set; }

    public string HorizontalTypeName { get; set; } = string.Empty;

    public string VerticalTypeName { get; set; } = string.Empty;

    internal static int IndexOfName(string[] typeNames, string? savedName)
    {
        if (string.IsNullOrEmpty(savedName))
        {
            return 0;
        }

        int index = Array.IndexOf(typeNames, savedName);
        return index < 0 ? 0 : index;
    }

    private DimensionAlgorithmSettings(List<DimStepState> steps, Dictionary<string, double> values, Dictionary<DimStep, bool> shown)
    {
        Steps = steps;
        Values = values;
        Shown = shown;
    }

    public static bool DefaultLayerShown(DimStep step) => step is DimStep.Dimensions or DimStep.Text;

    internal static bool CanShowLayer(DimStep step, bool debugEnabled)
        => step != DimStep.Analysis && !DimensionSettingsCatalog.IsJournalOnly(step)
            && (debugEnabled || step is DimStep.Dimensions or DimStep.Text);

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
    {
        if (type == typeof(int))
        {
            return (int)Math.Round(value);
        }

        return value;
    }

    public IEnumerable<DimStepState> StepsOf(bool roomScope)
        => Steps.Where(state => DimensionSettingsCatalog.IsRoomStep(state.Step) == roomScope);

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
            string text = (string?)element.Attribute("Value") ?? string.Empty;
            if (_infos.TryGetValue(name, out ThresholdInfo? info) && info.TryParse(text, out double value))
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
        ReadDebug(root, settings);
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
            steps.Add(new XElement("Step", new XAttribute("Name", state.Step), new XAttribute("Enabled", state.Enabled)));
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
            if (pair.Value == DefaultLayerShown(pair.Key))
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

        // Слой 03 включён — категорию пишем явно: без неё файл прочтётся как старый и перенесёт Finish в категорию.
        if (RoomCategoryShown || Shown[DimStep.Finish])
        {
            shown.Add(new XElement("RoomCategory", new XAttribute("Value", RoomCategoryShown)));
        }

        // Порядок по умолчанию не пишется: файл без <Steps> берёт будущее умолчание.
        var root = new XElement(RootName);
        if (!Steps.SequenceEqual(DefaultSteps()))
        {
            root.Add(steps);
        }

        root.Add(thresholds);
        // Пустой элемент отличает новую настройку от старого общего режима отладки.
        root.Add(debug);
        if (shown.HasElements)
        {
            root.Add(shown);
        }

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

    private static DimStep[] DefaultOrder() => [.. DimensionSettingsCatalog.RoomSteps, .. DimensionSettingsCatalog.PlanSteps];

    private static List<DimStepState> DefaultSteps() => [.. DefaultOrder().Select(static step => new DimStepState(step, Enabled: true))];

    private static Dictionary<DimStep, bool> DefaultShown()
        => Enum.GetValues(typeof(DimStep)).Cast<DimStep>().ToDictionary(static step => step, DefaultLayerShown);

    private void NormalizeVisibility()
    {
        foreach (DimStep step in Shown.Keys.ToArray())
        {
            bool debugEnabled = DebugEnabled.TryGetValue(step, out bool enabled) && enabled;
            if (!CanShowLayer(step, debugEnabled))
            {
                Shown[step] = false;
            }
        }
    }

    private static void ReadDebug(XElement root, DimensionAlgorithmSettings settings)
    {
        XElement? debug = root.Element("Debug");
        if (debug is null)
        {
            // В старом формате общий режим создавал снимки только видимых этапов.
            XElement? rooms = root.Element("Shown")?.Element("Rooms");
            if (rooms is not null && FlagOn(rooms))
            {
                foreach (DimStep step in settings.DebugEnabled.Keys.ToArray())
                {
                    settings.DebugEnabled[step] = settings.Shown[step];
                }
            }

            return;
        }

        foreach (XElement element in debug.Elements("Step"))
        {
            string name = (string?)element.Attribute("Name") ?? string.Empty;
            if (TryParseStep(name, out DimStep step) && settings.DebugEnabled.ContainsKey(step))
            {
                settings.DebugEnabled[step] = FlagOn(element);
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
            if (TryParseStep(raw, out DimStep step) && settings.Shown.ContainsKey(step))
            {
                settings.Shown[step] = FlagOn(layer);
            }
        }

        // Файлы до своей галочки «Помещения»: Finish=true означал категорию, слоя 03 тогда не рисовалось.
        XElement? roomCategory = element.Element("RoomCategory");
        if (roomCategory is null)
        {
            settings.RoomCategoryShown = settings.Shown[DimStep.Finish];
            settings.Shown[DimStep.Finish] = DefaultLayerShown(DimStep.Finish);
        }
        else
        {
            settings.RoomCategoryShown = FlagOn(roomCategory);
        }
    }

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
    // Комната остаётся перед планом.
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
            if (TryParseStep(name, out DimStep step)
                && DimensionSettingsCatalog.IsMovable(step)
                && read.All(state => state.Step != step))
            {
                read.Add(new DimStepState(step, FlagOn(stepElement, "Enabled")));
            }
        }

        DimStep[] order = DefaultOrder();
        for (int i = 0; i < order.Length; i++)
        {
            DimStep step = order[i];
            if (read.Any(state => state.Step == step))
            {
                continue;
            }

            // Сразу после своего предшественника по умолчанию (он уже есть: порядок идёт слева направо), у первого — в начало.
            // Так SmallRoom не уходит за Faces, а в переставленном порядке новый шаг остаётся рядом с соседом.
            int at = i == 0 ? 0 : read.FindIndex(state => state.Step == order[i - 1]) + 1;
            read.Insert(at, new DimStepState(step, Enabled: true));
        }

        return
        [
            .. read.Where(static state => DimensionSettingsCatalog.IsRoomStep(state.Step)),
            .. read.Where(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step)),
        ];
    }

    // Старое имя шага 07 в XML — SmallWinner.
    private static bool TryParseStep(string name, out DimStep step)
    {
        if (Enum.TryParse(name, out step))
        {
            return true;
        }

        if (string.Equals(name, "SmallWinner", StringComparison.Ordinal))
        {
            step = DimStep.SmallRoom;
            return true;
        }

        step = default;
        return false;
    }
}
