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
        return settings;
    }

    public bool TrySave(string path)
    {
        var steps = new XElement("Steps", new XAttribute("Order", StepOrderVersion));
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
        foreach (DimStep step in Enum.GetValues(typeof(DimStep)))
        {
            bool visible = Shown[step];
            if (visible != DefaultLayerShown(step))
            {
                shown.Add(new XElement("Layer", new XAttribute("Name", step), new XAttribute("Value", visible)));
            }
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

    // 7 — Выбор победителя сразу перед Дотягиванием и берёт включение Встречных; 6 — Грани стен первые в группе плана; 5 — Встречные вложенные перед Продолжением вдоль; 4 — Дотягивание концов последнее в группе плана; 3 — оно и Слияние попутных поменялись местами; 2 — Слияние попутных до Встречных. Нет Order — ещё старше.
    private const int StepOrderVersion = 7;

    private const int WinnerBeforeExtendVersion = 7;

    private const int FacesAfterOffsetVersion = 6;

    private const int ContinueAfterOppositeVersion = 5;

    private const int ExtendLastVersion = 4;

    private const int SwapExtendAndCrossMergeVersion = 3;

    private const int OppositeAfterCrossMergeVersion = 2;

    // Нет атрибута — 0.
    private static int OrderVersion(XElement steps)
        => int.TryParse((string?)steps.Attribute("Order"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int order)
            ? order
            : 0;

    // Старый файл держал Встречные до Слияния попутных: один раз ставим их сразу за ним.
    private static void MoveOppositeAfterCrossMerge(List<DimStepState> steps)
    {
        int opposite = steps.FindIndex(static state => state.Step == DimStep.Opposite);
        int cross = steps.FindIndex(static state => state.Step == DimStep.CrossMerge);
        if (opposite < 0 || cross < 0 || opposite > cross)
        {
            return;
        }

        DimStepState moved = steps[opposite];
        steps.RemoveAt(opposite);
        steps.Insert(cross, moved);
    }

    // Старый файл держал Дотягивание концов до Слияния попутных: один раз меняем местами.
    private static void SwapExtendAndCrossMerge(List<DimStepState> steps)
    {
        int extend = steps.FindIndex(static state => state.Step == DimStep.Extend);
        int cross = steps.FindIndex(static state => state.Step == DimStep.CrossMerge);
        if (extend < 0 || cross < 0 || extend > cross)
        {
            return;
        }

        DimStepState moved = steps[extend];
        steps[extend] = steps[cross];
        steps[cross] = moved;
    }

    // Старый файл держал Продолжение вдоль раньше Встречных: один раз меняем местами.
    private static void SwapOppositeBeforeContinue(List<DimStepState> steps)
    {
        int continueIndex = steps.FindIndex(static state => state.Step == DimStep.Continue);
        int opposite = steps.FindIndex(static state => state.Step == DimStep.Opposite);
        if (continueIndex < 0 || opposite < 0 || opposite < continueIndex)
        {
            return;
        }

        (steps[continueIndex], steps[opposite]) = (steps[opposite], steps[continueIndex]);
    }

    // Старый файл держал выбор победителя на месте Встречных: один раз ставим сразу перед Дотягиванием.
    private static void MoveWinnerBeforeExtend(List<DimStepState> steps)
    {
        int winner = steps.FindIndex(static state => state.Step == DimStep.Winner);
        int extend = steps.FindIndex(static state => state.Step == DimStep.Extend);
        if (winner < 0 || extend < 0 || winner + 1 == extend)
        {
            return;
        }

        DimStepState moved = steps[winner];
        steps.RemoveAt(winner);
        steps.Insert(steps.FindIndex(static state => state.Step == DimStep.Extend), moved);
    }

    // Старый файл держал Дотягивание концов раньше конца группы плана: один раз ставим последним.
    private static void MoveExtendLast(List<DimStepState> steps)
    {
        int extend = steps.FindIndex(static state => state.Step == DimStep.Extend);
        if (extend < 0 || extend == steps.Count - 1)
        {
            return;
        }

        DimStepState moved = steps[extend];
        steps.RemoveAt(extend);
        steps.Add(moved);
    }

    // Shared — старое имя Встречных. OppositeCollinearPerpMm — порог продолжения вдоль до отдельного шага.
    private static string LegacyStepName(string? name)
        => name == "Shared" ? nameof(DimStep.Opposite) : name ?? string.Empty;

    private static string LegacyThresholdName(string? name)
        => name switch
        {
            "OppositeCollinearPerpMm" => nameof(DimensionThresholds.ContinueCollinearPerpMm),
            "ContourRayMaxExtensionMm" or "ReachWallMaxMm" => nameof(DimensionThresholds.ReachToWallMaxMm),
            "BoundaryIdPlanProbeSizeMm" or "DimensionIdOutlineMm" => nameof(DimensionThresholds.ElementSearchMm),
            _ => name ?? string.Empty,
        };

    // Нет Вложенных — сразу за Дотягиванием концов. Прочий новый шаг включён и в конце, до разделения групп.
    private static List<DimStepState>? ReadSteps(XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        // Gap — снятые Короткие. Есть Weight — Отсев линий встаёт на место Gap, включение остаётся у Weight.
        bool weightInFile = element.Elements("Step").Any(static step => (string?)step.Attribute("Name") == nameof(DimStep.Weight));
        XElement? weightStep = element.Elements("Step").FirstOrDefault(static step => (string?)step.Attribute("Name") == nameof(DimStep.Weight));
        var read = new List<DimStepState>();
        foreach (XElement stepElement in element.Elements("Step"))
        {
            string raw = (string?)stepElement.Attribute("Name") ?? string.Empty;
            if (raw == "Gap" && weightInFile)
            {
                if (read.All(static state => state.Step != DimStep.Weight))
                {
                    read.Add(new DimStepState(DimStep.Weight, StepEnabled(weightStep!)));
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
            if (step is DimStep.Continue or DimStep.Winner || read.Any(state => state.Step == step))
            {
                continue;
            }

            int extend = step == DimStep.Nested
                ? read.FindIndex(static state => state.Step == DimStep.Extend)
                : -1;
            read.Insert(extend >= 0 ? extend + 1 : read.Count, new DimStepState(step, Enabled: true));
        }

        int order = OrderVersion(element);
        if (order < OppositeAfterCrossMergeVersion)
        {
            MoveOppositeAfterCrossMerge(read);
        }

        if (order < SwapExtendAndCrossMergeVersion)
        {
            SwapExtendAndCrossMerge(read);
        }

        if (order < ExtendLastVersion)
        {
            MoveExtendLast(read);
        }

        if (order < ContinueAfterOppositeVersion)
        {
            SwapOppositeBeforeContinue(read);
        }

        // Продолжение вдоль раньше было началом Встречных: в старом файле без шага встаёт сразу за ними и берёт их включение.
        if (read.All(static state => state.Step != DimStep.Continue))
        {
            int opposite = read.FindIndex(static state => state.Step == DimStep.Opposite);
            bool enabled = opposite >= 0 && read[opposite].Enabled;
            read.Insert(opposite >= 0 ? opposite + 1 : read.Count, new DimStepState(DimStep.Continue, enabled));
        }

        // Выбор победителя раньше снимал линию внутри Встречных. Включение то же, место — перед Дотягиванием.
        int retired = read.FindIndex(static state => state.Step == DimStep.Opposite);
        if (retired >= 0)
        {
            read[retired] = read[retired] with { Step = DimStep.Winner };
        }

        if (read.All(static state => state.Step != DimStep.Winner))
        {
            int extend = read.FindIndex(static state => state.Step == DimStep.Extend);
            read.Insert(extend >= 0 ? extend : read.Count, new DimStepState(DimStep.Winner, Enabled: true));
        }

        if (order < WinnerBeforeExtendVersion)
        {
            MoveWinnerBeforeExtend(read);
        }

        // Группа комнаты всегда перед планом. Старый файл без Граней стен ставит их сразу за комнатой.
        List<DimStepState> ordered =
        [
            .. read.Where(static state => DimensionSettingsCatalog.IsRoomStep(state.Step)),
            .. read.Where(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step)),
        ];
        if (order < FacesAfterOffsetVersion)
        {
            PlaceFacesFirstInPlan(ordered);
        }

        return ordered;
    }

    private static void PlaceFacesFirstInPlan(List<DimStepState> steps)
    {
        int faces = steps.FindIndex(static state => state.Step == DimStep.Faces);
        int plan = steps.FindIndex(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step));
        if (faces < 0 || plan < 0 || faces == plan)
        {
            return;
        }

        DimStepState moved = steps[faces];
        steps.RemoveAt(faces);
        steps.Insert(plan, moved);
    }

    private static bool StepEnabled(XElement step)
        => !string.Equals((string?)step.Attribute("Enabled"), "false", StringComparison.OrdinalIgnoreCase);
}
