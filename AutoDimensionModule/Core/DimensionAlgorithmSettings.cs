using CommonUtils.FileSystem;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace AutoDimensionModule.Core;

internal readonly record struct DimStepState(DimStep Step, bool Enabled);

internal sealed class DimensionAlgorithmSettings
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "AutoDimensionAlgorithm.xml");

    private const string RootName = "AutoDimensionAlgorithm";

    private const string PairScoreVersion = "2";

    private const string ResultScoreVersion = "2";

    private const string LineScoreVersion = "4";

    private const string RoomScope = "Room";

    private static readonly Dictionary<string, PropertyInfo> _properties = typeof(DimensionThresholds)
        .GetProperties(BindingFlags.Public | BindingFlags.Static)
        .ToDictionary(static property => property.Name, StringComparer.Ordinal);

    private static readonly Dictionary<string, ThresholdInfo> _infos = DimensionSettingsCatalog.Items
        .ToDictionary(static info => info.Name, StringComparer.Ordinal);

    private static readonly Dictionary<string, double> _defaults = ReadThresholds();

    public List<DimStepState> Steps { get; }

    internal static bool CanReorderSteps =>
#if DEBUG
        true;
#else
        false;
#endif

    public Dictionary<string, double> Values { get; }

    public Dictionary<DimStep, bool> Shown { get; }

    public Dictionary<DimStep, bool> DebugEnabled { get; } = Enum.GetValues(typeof(DimStep))
        .Cast<DimStep>()
        .ToDictionary(static step => step, static _ => false);

    public bool AnyDebugEnabled => IsAnyDebugEnabled(DebugEnabled.Values);

    internal static bool IsAnyDebugEnabled(IEnumerable<bool> stageFlags) => stageFlags.Any(static enabled => enabled);

    public bool RoomCategoryShown { get; set; }

    public bool DimensionsCategoryShown { get; set; }

    public bool LineSelectionEnabled { get; set; } = true;

    public bool PlanningEnabled { get; set; }

    internal bool IsEnabled(DimStep step) => step switch
    {
        DimStep.DupRef => LineSelectionEnabled,
        DimStep.Planning => PlanningEnabled,
        DimStep.Analysis => AnalysisEnabled,
        _ => Steps.All(state => state.Step != step || state.Enabled),
    };

    internal string DescribeSettings()
    {
        DimStep[] stages = [.. DimensionSettingsCatalog.Stages.Select(static stage => stage.Step)];
        static string FormatBoolean(bool value) => value ? "yes" : "no";
        static string FormatStageNumbers(IEnumerable<DimStep> steps) =>
            string.Join(",", steps.Select(DimensionSettingsCatalog.GetStageNumber).OrderBy(static number => number, StringComparer.Ordinal)) is { Length: > 0 } text ? text : "none";
        return $"Settings: disabled {FormatStageNumbers(stages.Where(step => !IsEnabled(step)))}; " +
            $"debug {FormatStageNumbers(stages.Where(step => DebugEnabled.TryGetValue(step, out bool on) && on))}; " +
            $"visible {FormatStageNumbers(stages.Where(step => Shown.TryGetValue(step, out bool on) && on))}; " +
            $"categories: rooms {FormatBoolean(RoomCategoryShown)}, dimensions {FormatBoolean(DimensionsCategoryShown)}.";
    }

    public bool AnalysisEnabled { get; set; } = AnalysisThisSession;

    public static bool AnalysisThisSession { get; set; }

    public string HorizontalTypeName { get; set; } = string.Empty;

    public string VerticalTypeName { get; set; } = string.Empty;

    internal static int FindSavedTypeIndex(string[] typeNames, string? savedName)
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

    internal static bool IsLayerShown(IReadOnlyDictionary<DimStep, bool>? shown, DimStep step)
        => shown is null || (shown.TryGetValue(step, out bool value) && value);

    public static DimensionAlgorithmSettings CreateDefault()
    {
        return new DimensionAlgorithmSettings(
            CreateDefaultSteps(),
            new Dictionary<string, double>(_defaults, StringComparer.Ordinal),
            CreateDefaultLayerVisibility());
    }

    public static double GetDefaultValue(string name) => _defaults[name];

    internal static object ConvertThresholdValue(Type type, double value)
        => type == typeof(int) ? (int)Math.Round(value) : (object)value;

    public IEnumerable<DimStepState> GetStepsInGroup(StageGroup group)
        => Steps.Where(state => DimensionSettingsCatalog.GetStage(state.Step).Group == group);

    public void ApplyThresholdValues()
    {
        foreach (KeyValuePair<string, double> pair in Values)
        {
            PropertyInfo property = _properties[pair.Key];
            property.SetValue(null, ConvertThresholdValue(property.PropertyType, pair.Value));
        }
    }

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
        settings.LineSelectionEnabled = root.Element(nameof(DimStep.DupRef)) is not { } selection || IsXmlFlagEnabled(selection, "Enabled");
        settings.PlanningEnabled = root.Element(PlanningElement) is { } planning && IsXmlFlagEnabled(planning, "Enabled");
        if (root.Element(nameof(DimStep.Analysis)) is { } analysis)
        {
            settings.AnalysisEnabled = IsXmlFlagEnabled(analysis, "Enabled");
        }
        settings.DimensionsCategoryShown = root.Element("DimensionsCategory") is { } dimensionsCategory
            ? IsXmlFlagEnabled(dimensionsCategory)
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

        var root = new XElement(RootName, new XAttribute(nameof(PairScoreVersion), PairScoreVersion), new XAttribute(nameof(ResultScoreVersion), ResultScoreVersion), new XAttribute(nameof(LineScoreVersion), LineScoreVersion));
        if (!LineSelectionEnabled)
        {
            root.Add(new XElement(nameof(DimStep.DupRef), new XAttribute("Enabled", false)));
        }
        if (PlanningEnabled)
        {
            root.Add(new XElement(PlanningElement, new XAttribute("Enabled", true)));
        }
        if (!Steps.SequenceEqual(CreateDefaultSteps()))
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
            FileCleaner.MoveOver(temp, path);

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            TryDelete(temp);
            return false;
        }
    }

    private static DimStep[] GetDefaultStepOrder() => [.. DimensionSettingsCatalog.PreparationSteps, .. DimensionSettingsCatalog.RoomSteps, .. DimensionSettingsCatalog.PlanSteps];

    private static List<DimStepState> CreateDefaultSteps() => [.. GetDefaultStepOrder().Select(static step => new DimStepState(step, Enabled: true))];

    private static Dictionary<DimStep, bool> CreateDefaultLayerVisibility()
        => Enum.GetValues(typeof(DimStep)).Cast<DimStep>().ToDictionary(static step => step, static _ => false);

    private void NormalizeVisibility()
    {
        foreach (DimStep step in DebugEnabled.Keys.ToArray())
        {
            DebugEnabled[step] &= IsEnabled(step);
        }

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
                settings.DebugEnabled[step] = IsXmlFlagEnabled(element)
                    || (step == DimStep.DupRef && settings.DebugEnabled[step]);
                // Прежняя отладка 14 «Общие грани и размеры» включала и журнал создания размеров.
                if (step == DimStep.Dimensions && settings.DebugEnabled[step])
                {
                    settings.DebugEnabled[DimStep.Creation] = true;
                }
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
                settings.Shown[step] = IsXmlFlagEnabled(layer)
                    || (step == DimStep.DupRef && settings.Shown[step]);
            }
        }

        XElement? roomCategory = element.Element("RoomCategory");
        settings.RoomCategoryShown = roomCategory is not null && IsXmlFlagEnabled(roomCategory);
    }

    private const string PlanningElement = "Planning";

    private static bool IsXmlFlagEnabled(XElement element, string attribute = "Value")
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
                read.Add(new DimStepState(step, IsXmlFlagEnabled(stepElement, "Enabled") || step == DimStep.Faces || DimensionSettingsCatalog.IsRoomStep(step)));
            }
        }

        bool extendWasOnPlan = element.Elements("Step").Any(static step =>
            (string?)step.Attribute("Name") == nameof(DimStep.Extend)
            && (string?)step.Attribute("Scope") != RoomScope);

        DimStep[] order = GetDefaultStepOrder();
        for (int i = 0; i < order.Length; i++)
        {
            DimStep step = order[i];
            if (read.Any(state => state.Step == step))
            {
                continue;
            }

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
            .. read.Where(static state => DimensionSettingsCatalog.GetStage(state.Step).Group == StageGroup.Preparation),
            .. read.Where(static state => DimensionSettingsCatalog.IsRoomStep(state.Step)),
            .. read.Where(static state => DimensionSettingsCatalog.GetStage(state.Step).Group == StageGroup.Plan),
        ];
    }
}
