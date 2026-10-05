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

    // Старый файл только для чтения при миграции.
    internal static readonly string LegacyTypesFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "AutoDimension.xml");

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

    // Видимость после прогона: слой шага, «Размеры», «Помещения».
    public Dictionary<DimStep, bool> Shown { get; }

    public bool RoomsShown { get; set; }

    // Отчёт в AutoDimensionAnalysis.md после раскладки. Прогон не повторяет: алгоритм не меняется.
    public bool AnalysisEnabled { get; set; } = true;

    public bool DimensionsShown
    {
        get => Shown[DimStep.Dimensions];
        set => Shown[DimStep.Dimensions] = value;
    }

    public string HorizontalTypeName { get; set; } = string.Empty;

    public string VerticalTypeName { get; set; } = string.Empty;

    internal static int IndexOfName(IReadOnlyList<string> typeNames, string? savedName)
    {
        if (string.IsNullOrEmpty(savedName))
        {
            return 0;
        }

        for (int i = 0; i < typeNames.Count; i++)
        {
            if (string.Equals(typeNames[i], savedName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }

    private DimensionAlgorithmSettings(
        List<DimStepState> steps,
        Dictionary<string, double> values,
        Dictionary<DimStep, bool> shown,
        bool roomsShown)
    {
        Steps = steps;
        Values = values;
        Shown = shown;
        RoomsShown = roomsShown;
    }

    public static bool DefaultLayerShown(DimStep step) => step is DimStep.Dimensions or DimStep.Text;

    public static DimensionAlgorithmSettings CreateDefault()
    {
        return new DimensionAlgorithmSettings(
            DefaultSteps(),
            new Dictionary<string, double>(_defaults, StringComparer.Ordinal),
            DefaultShown(),
            roomsShown: true);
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

    // Порядок, включение и пороги. Видимость меняют без нового прогона.
    public bool SameAlgorithm(DimensionAlgorithmSettings other)
        => Steps.SequenceEqual(other.Steps)
            && Values.Count == other.Values.Count
            && Values.All(pair => other.Values.TryGetValue(pair.Key, out double value) && value == pair.Value);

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
            string name = LegacyThresholdName((string?)element.Attribute("Name"));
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
        settings.AnalysisEnabled = root.Element("Analysis") is not XElement analysis || StepEnabled(analysis);
        settings.HorizontalTypeName = root.Element("HorizontalType")?.Value ?? string.Empty;
        settings.VerticalTypeName = root.Element("VerticalType")?.Value ?? string.Empty;
        if (string.IsNullOrEmpty(settings.HorizontalTypeName))
        {
            ReadLegacyTypes(settings);
        }

        return settings;
    }

    public bool TrySave(string path)
    {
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

        if (!RoomsShown)
        {
            shown.Add(new XElement("Rooms", new XAttribute("Value", false)));
        }

        // Порядок по умолчанию не пишется: файл без <Steps> берёт будущее умолчание.
        var root = new XElement(RootName);
        if (!Steps.SequenceEqual(DefaultSteps()))
        {
            root.Add(steps);
        }

        root.Add(thresholds);
        if (shown.HasElements)
        {
            root.Add(shown);
        }

        if (!AnalysisEnabled)
        {
            root.Add(new XElement("Analysis", new XAttribute("Enabled", false)));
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
        => Enum.GetValues(typeof(DimStep)).Cast<DimStep>()
            .Where(static step => step != DimStep.Opposite)
            .ToDictionary(static step => step, DefaultLayerShown);

    private static void ReadShown(XElement? element, DimensionAlgorithmSettings settings)
    {
        if (element is null)
        {
            return;
        }

        bool weightLayer = element.Elements("Layer").Any(static layer => (string?)layer.Attribute("Name") == nameof(DimStep.Weight));
        foreach (XElement layer in element.Elements("Layer"))
        {
            string raw = (string?)layer.Attribute("Name") ?? string.Empty;
            if (raw == "Gap" && weightLayer)
            {
                continue;
            }

            string layerName = raw == "Gap" ? nameof(DimStep.Weight) : LegacyStepName(raw);
            if (Enum.TryParse(layerName, out DimStep step) && settings.Shown.ContainsKey(step))
            {
                settings.Shown[step] = !string.Equals((string?)layer.Attribute("Value"), "false", StringComparison.OrdinalIgnoreCase);
            }
        }

        XElement? rooms = element.Element("Rooms");
        if (rooms is not null)
        {
            settings.RoomsShown = !string.Equals((string?)rooms.Attribute("Value"), "false", StringComparison.OrdinalIgnoreCase);
        }
    }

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

    // Shared — старое имя Встречных.
    private static string LegacyStepName(string? name)
        => name == "Shared" ? nameof(DimStep.Opposite) : name ?? string.Empty;

    private static string LegacyThresholdName(string? name)
        => name switch
        {
            "RoomOffsetWideGapMm" => nameof(DimensionThresholds.RoomOffsetSmallAxisGapMm),
            "RoomOffsetWideGapCorrectionMm" => nameof(DimensionThresholds.RoomOffsetSmallAxisGapCorrectionMm),
            "RoomOffsetMidGapMm" => nameof(DimensionThresholds.RoomOffsetMediumAxisGapMm),
            "RoomOffsetMidGapCorrectionMm" => nameof(DimensionThresholds.RoomOffsetMediumAxisGapCorrectionMm),
            "RoomOffsetFarGapMm" => nameof(DimensionThresholds.RoomOffsetLargeAxisGapMm),
            "RoomOffsetFarGapCorrectionMm" => nameof(DimensionThresholds.RoomOffsetLargeAxisGapCorrectionMm),
            "WallReachMinWidthMm" => nameof(DimensionThresholds.WallAxisMinWidthMm),
            "WallGapSampleStepMm" => nameof(DimensionThresholds.AlongProbeStepMm),
            "MergeNestedWallGapMm" => nameof(DimensionThresholds.MergeWallAxisMinMm),
            "SameShiftWallAxisMm" => nameof(DimensionThresholds.SameShiftOwnWallMaxMm),
            "OppositeShiftWallAxisMm" => nameof(DimensionThresholds.OppositeShiftOwnWallMaxMm),
            "FilterPairMaxPerpMm" => nameof(DimensionThresholds.WinnerNestedMaxPerpMm),
            "ParallelWallAxisMm" => nameof(DimensionThresholds.ParallelWallAxisMaxMm),
            "ContourRayMaxExtensionMm" or "ReachWallMaxMm" => nameof(DimensionThresholds.ReachToWallMaxMm),
            "BoundaryIdPlanProbeSizeMm" or "DimensionIdOutlineMm" => nameof(DimensionThresholds.ElementSearchMm),
            _ => name ?? string.Empty,
        };

    // Nested и Continue — снятые шаги, вошли в Жадную склейку. Нет шага в файле — в конец группы, кроме коллинеарной склейки: она встаёт перед жадной.
    private static List<DimStepState>? ReadSteps(XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        // Gap — снятые Короткие. Есть Weight — Отсев линий встаёт на место Gap, включение остаётся у Weight.
        XElement? weightStep = element.Elements("Step").FirstOrDefault(static step => (string?)step.Attribute("Name") == nameof(DimStep.Weight));
        var read = new List<DimStepState>();
        foreach (XElement stepElement in element.Elements("Step"))
        {
            string raw = (string?)stepElement.Attribute("Name") ?? string.Empty;
            if (raw == "Gap" && weightStep is not null)
            {
                if (read.All(static state => state.Step != DimStep.Weight))
                {
                    read.Add(new DimStepState(DimStep.Weight, StepEnabled(weightStep)));
                }

                continue;
            }

            string name = raw == "Gap" ? nameof(DimStep.Weight) : LegacyStepName(raw);
            bool known = Enum.TryParse(name, out DimStep step)
                && (step == DimStep.Opposite || DimensionSettingsCatalog.IsMovable(step))
                && read.All(state => state.Step != step);
            if (known)
            {
                read.Add(new DimStepState(step, StepEnabled(stepElement)));
            }
        }

        foreach (DimStep step in DefaultOrder())
        {
            if (step is DimStep.Winner or DimStep.LongMerge || read.Any(state => state.Step == step))
            {
                continue;
            }

            read.Add(new DimStepState(step, Enabled: true));
        }

        // Выбор победителя раньше снимал линию внутри Встречных. Включение то же, место — как у Встречных в файле.
        int retired = read.FindIndex(static state => state.Step == DimStep.Opposite);
        if (retired >= 0)
        {
            read[retired] = read[retired] with { Step = DimStep.Winner };
        }

        // Дотягивание концов раньше шло после выбора победителя.
        int winnerAt = read.FindIndex(static state => state.Step == DimStep.Winner);
        int extendAt = read.FindIndex(static state => state.Step == DimStep.Extend);
        if (winnerAt >= 0 && extendAt >= 0 && winnerAt < extendAt)
        {
            DimStepState winner = read[winnerAt];
            read.RemoveAt(winnerAt);
            // winnerAt < extendAt: после RemoveAt индекс Extend сдвинулся на −1, старый extendAt = место сразу после него.
            read.Insert(extendAt, winner);
        }

        if (read.All(static state => state.Step != DimStep.Winner))
        {
            int extend = read.FindIndex(static state => state.Step == DimStep.Extend);
            read.Insert(extend >= 0 ? extend + 1 : read.Count, new DimStepState(DimStep.Winner, Enabled: true));
        }

        // Коллинеарная склейка длинных — сразу перед жадной, даже в старом файле.
        if (read.All(static state => state.Step != DimStep.LongMerge))
        {
            int cross = read.FindIndex(static state => state.Step == DimStep.CrossMerge);
            read.Insert(cross >= 0 ? cross : read.Count, new DimStepState(DimStep.LongMerge, Enabled: true));
        }

        // Группа комнаты всегда перед планом. Порядок внутри группы — как в файле.
        return
        [
            .. read.Where(static state => DimensionSettingsCatalog.IsRoomStep(state.Step)),
            .. read.Where(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step)),
        ];
    }

    private static bool StepEnabled(XElement step)
        => !string.Equals((string?)step.Attribute("Enabled"), "false", StringComparison.OrdinalIgnoreCase);

    private static void ReadLegacyTypes(DimensionAlgorithmSettings settings)
    {
        XElement? root = TryReadRoot(LegacyTypesFilePath);
        if (root is null || root.Name.LocalName != "AutoDimension")
        {
            return;
        }

        settings.HorizontalTypeName = root.Element("HorizontalType")?.Value ?? string.Empty;
        settings.VerticalTypeName = root.Element("VerticalType")?.Value ?? string.Empty;
    }
}
