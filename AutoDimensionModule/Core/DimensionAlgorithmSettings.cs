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
        "Settings",
        "AutoDimensionAlgorithm.xml");

    private const string RootName = "AutoDimensionAlgorithm";

    private const string ScoreVersion = "2";

    private const string MergeThresholdVersion = "1";

    private const string WallAxisVersion = "1";

    private static readonly Dictionary<string, PropertyInfo> _properties = typeof(DimensionThresholds)
        .GetProperties(BindingFlags.Public | BindingFlags.Static)
        .ToDictionary(static property => property.Name, StringComparer.Ordinal);

    private static readonly Dictionary<string, ThresholdInfo> _infos = DimensionSettingsCatalog.Items
        .ToDictionary(static info => info.Name, StringComparer.Ordinal);

    private static readonly Dictionary<string, double> _defaults = ReadThresholds();

    public IReadOnlyList<DimStepState> Steps { get; private set; }

    public Dictionary<string, double> Values { get; }

    public Dictionary<DimStep, bool> Shown { get; }

    public Dictionary<DimStep, bool> DebugEnabled { get; } = Enum.GetValues(typeof(DimStep))
        .Cast<DimStep>()
        .ToDictionary(static step => step, static _ => false);

    public bool AnyDebugEnabled => DebugEnabled.Values.Any(static enabled => enabled);

    public bool PerimeterEnabled { get; set; } = true;

    public bool RoomsEnabled { get; set; } = true;

    public bool DimensionsEnabled { get; set; } = true;

    internal bool ReplaceExistingDimensions => PerimeterEnabled && RoomsEnabled && DimensionsEnabled;

    internal bool IsGroupEnabled(DimStep step) => DimensionSettingsCatalog.GetStage(step).Section switch
    {
        StageSection.Perimeter => PerimeterEnabled,
        StageSection.Rooms => RoomsEnabled,
        StageSection.Output => DimensionsEnabled,
        _ => true,
    };

    public bool LineSelectionEnabled { get; set; } = true;

    public bool ReferenceDeduplicationEnabled { get; set; } = true;

    public bool SharedMergeEnabled { get; set; } = true;

    public bool ShortMergeEnabled
    {
        get => SharedMergeEnabled;
        set => SharedMergeEnabled = value;
    }

    public bool PlanningEnabled { get; set; } = true;

    internal bool IsEnabled(DimStep step) => step switch
    {
        DimStep.DupRef => LineSelectionEnabled,
        DimStep.Dimensions => ReferenceDeduplicationEnabled,
        DimStep.SharedMerge => SharedMergeEnabled,
        DimStep.Planning => PlanningEnabled,
        _ => Steps.All(state => state.Step != step || state.Enabled),
    };

    internal void SetOptionalStageEnabled(DimStep step, bool enabled)
    {
        switch (step)
        {
            case DimStep.CrossMerge or DimStep.Extend:
                Steps = Steps.Select(state => state.Step == step ? state with { Enabled = enabled } : state).ToList().AsReadOnly();
                break;
            case DimStep.DupRef:
                LineSelectionEnabled = enabled;
                break;
            case DimStep.Dimensions:
                ReferenceDeduplicationEnabled = enabled;
                break;
            case DimStep.SharedMerge:
                SharedMergeEnabled = enabled;
                break;
            case DimStep.Planning:
                PlanningEnabled = enabled;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(step));
        }
    }

    internal string DescribeSettings()
    {
        DimStep[] stages = [.. DimensionSettingsCatalog.Stages.Select(static stage => stage.Step)];
        static string FormatStageNumbers(IEnumerable<DimStep> steps) =>
            string.Join(",", steps.Select(DimensionSettingsCatalog.GetStageNumber).OrderBy(static number => number, StringComparer.Ordinal)) is { Length: > 0 } text ? text : "none";
        return $"Settings: disabled {FormatStageNumbers(stages.Where(step => !IsEnabled(step) || !IsGroupEnabled(step)))}; " +
            $"debug {FormatStageNumbers(stages.Where(step => DebugEnabled.TryGetValue(step, out bool on) && on))}; " +
            $"visible {FormatStageNumbers(stages.Where(step => Shown.TryGetValue(step, out bool on) && on))}.";
    }

    public string HorizontalTypeName { get; set; } = string.Empty;

    public string VerticalTypeName { get; set; } = string.Empty;

    internal static int FindSavedTypeIndex(string[] typeNames, string? savedName)
        => string.IsNullOrEmpty(savedName) ? 0 : Math.Max(0, Array.IndexOf(typeNames, savedName));

    private DimensionAlgorithmSettings(List<DimStepState> steps, Dictionary<string, double> values, Dictionary<DimStep, bool> shown)
    {
        Steps = steps.AsReadOnly();
        Values = values;
        Shown = shown;
    }

    internal static bool CanShowLayer(DimStep step, bool debugEnabled)
        => !DimensionSettingsCatalog.GetStage(step).JournalOnly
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

        double? legacyMergeMaxPerp = null;
        bool hasExplicitMergeMaxPerp = false;
        foreach (XElement element in root.Element("Thresholds")?.Elements("Threshold") ?? [])
        {
            string name = (string?)element.Attribute("Name") ?? string.Empty;
            if ((string?)root.Attribute(nameof(MergeThresholdVersion)) != MergeThresholdVersion
                && name is nameof(DimensionThresholds.MergeMaxPerpMm) or "AuxiliaryMergePerpMm" or "BrickworkMergePerpMm" or "RoomHoleMergePerpMm" or "InsulationMergePerpMm")
            {
                continue;
            }
            if ((name == nameof(DimensionThresholds.MergePairMinScore) || name == nameof(DimensionThresholds.MergeLineMinScore))
                && (string?)root.Attribute(nameof(ScoreVersion)) != ScoreVersion)
            {
                continue;
            }
            if (name == nameof(DimensionThresholds.MergeWallAxisMinMm)
                && (string?)root.Attribute(nameof(WallAxisVersion)) != WallAxisVersion)
            {
                continue;
            }

            string text = (string?)element.Attribute("Value") ?? string.Empty;
            if (_infos.TryGetValue(name, out ThresholdInfo? info) && info.TryLoad(text, out double value))
            {
                settings.Values[name] = value;
                if (name == nameof(DimensionThresholds.MergeMaxPerpMm))
                {
                    hasExplicitMergeMaxPerp = true;
                }
            }
            else if (name is "AuxiliaryMergePerpMm" or "BrickworkMergePerpMm" or "RoomHoleMergePerpMm" or "InsulationMergePerpMm")
            {
                if (_infos.TryGetValue(nameof(DimensionThresholds.MergeMaxPerpMm), out ThresholdInfo? mergeInfo)
                    && mergeInfo.TryLoad(text, out double legacyVal))
                {
                    legacyMergeMaxPerp = legacyMergeMaxPerp is double prev ? Math.Max(prev, legacyVal) : legacyVal;
                }
            }
        }

        if (!hasExplicitMergeMaxPerp && legacyMergeMaxPerp is double migrated)
        {
            settings.Values[nameof(DimensionThresholds.MergeMaxPerpMm)] = migrated;
        }

        List<DimStepState>? steps = ReadSteps(root.Element("Steps"));
        if (steps is not null)
        {
            settings.Steps = steps.AsReadOnly();
        }

        ReadShown(root.Element("Shown"), settings);
        ReadDebug(root.Element("Debug"), settings);
        if (root.Element("Groups") is { } groups)
        {
            settings.PerimeterEnabled = IsXmlFlagEnabled(groups, "Perimeter");
            settings.RoomsEnabled = IsXmlFlagEnabled(groups, "Rooms");
            settings.DimensionsEnabled = IsXmlFlagEnabled(groups, "Dimensions");
        }
        settings.LineSelectionEnabled = root.Element(nameof(DimStep.DupRef)) is not { } selection || IsXmlFlagEnabled(selection, "Enabled");
        settings.ReferenceDeduplicationEnabled = root.Element("DeduplicateReferences") is not { } deduplication || IsXmlFlagEnabled(deduplication, "Enabled");
        settings.SharedMergeEnabled = (root.Element(nameof(DimStep.SharedMerge)) ?? root.Element("ShortMerge")) is not { } sharedMerge || IsXmlFlagEnabled(sharedMerge, "Enabled");
        if (root.Element(PlanningElement) is { } planning)
        {
            settings.PlanningEnabled = IsXmlFlagEnabled(planning, "Enabled");
        }
        settings.NormalizeVisibility();
        settings.HorizontalTypeName = root.Element("HorizontalType")?.Value ?? string.Empty;
        settings.VerticalTypeName = root.Element("VerticalType")?.Value ?? string.Empty;

        return settings;
    }

    public bool TrySave(string path)
    {
        NormalizeVisibility();
        var steps = new XElement("Steps");
        foreach (DimStepState state in Steps.Where(static state => !state.Enabled))
        {
            steps.Add(new XElement("Step", new XAttribute("Name", state.Step), new XAttribute("Enabled", false)));
        }

        var thresholds = new XElement("Thresholds");
        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            double value = Values[info.Name];
            if (value != _defaults[info.Name] || info.Name == nameof(DimensionThresholds.MergeMaxPerpMm))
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

        var root = new XElement(RootName, new XAttribute(nameof(ScoreVersion), ScoreVersion),
            new XAttribute(nameof(MergeThresholdVersion), MergeThresholdVersion),
            new XAttribute(nameof(WallAxisVersion), WallAxisVersion));
        if (!PerimeterEnabled || !RoomsEnabled || !DimensionsEnabled)
        {
            root.Add(new XElement("Groups", new XAttribute("Perimeter", PerimeterEnabled),
                new XAttribute("Rooms", RoomsEnabled), new XAttribute("Dimensions", DimensionsEnabled)));
        }
        if (!LineSelectionEnabled)
        {
            root.Add(new XElement(nameof(DimStep.DupRef), new XAttribute("Enabled", false)));
        }
        if (!ReferenceDeduplicationEnabled)
        {
            root.Add(new XElement("DeduplicateReferences", new XAttribute("Enabled", false)));
        }
        if (!SharedMergeEnabled)
        {
            root.Add(new XElement(nameof(DimStep.SharedMerge), new XAttribute("Enabled", false)));
        }
        root.Add(new XElement(PlanningElement, new XAttribute("Enabled", PlanningEnabled)));
        if (steps.HasElements)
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
                _ = Directory.CreateDirectory(directory);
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
            if (name == "Text")
            {
                name = nameof(DimStep.Creation);
            }
            if (name == "Winner")
            {
                name = nameof(DimStep.DupRef);
            }
            if (name == "ShortMerge")
            {
                name = nameof(DimStep.SharedMerge);
            }
            if (Enum.TryParse(name, out DimStep step) && settings.DebugEnabled.ContainsKey(step))
            {
                settings.DebugEnabled[step] = IsXmlFlagEnabled(element)
                    || ((step == DimStep.DupRef || step == DimStep.Creation) && settings.DebugEnabled[step]);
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
            if (raw == "Text")
            {
                raw = nameof(DimStep.Creation);
            }
            if (raw == "Winner")
            {
                raw = nameof(DimStep.DupRef);
            }
            if (raw == "ShortMerge" || raw == "14 DIM ShortMerge")
            {
                raw = nameof(DimStep.SharedMerge);
            }
            if (Enum.TryParse(raw, out DimStep step) && settings.Shown.ContainsKey(step))
            {
                settings.Shown[step] = IsXmlFlagEnabled(layer)
                    || ((step == DimStep.DupRef || step == DimStep.Creation) && settings.Shown[step]);
            }
        }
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

        return [.. CreateDefaultSteps().Select(state =>
        {
            XElement? saved = element.Elements("Step").FirstOrDefault(step => (string?)step.Attribute("Name") == state.Step.ToString());
            bool enabled = saved is null || IsXmlFlagEnabled(saved, "Enabled")
                || state.Step == DimStep.Faces || DimensionSettingsCatalog.IsRoomStep(state.Step);
            return state with { Enabled = enabled };
        })];
    }
}
