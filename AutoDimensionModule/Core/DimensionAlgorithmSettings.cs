using CommonUtils.FileSystem;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace AutoDimensionModule.Core;

internal readonly record struct DimStepState(DimStep Step, bool Enabled);

/// <summary>
/// Настройки алгоритма AUTODIM: порядок и включение шагов 04–10, видимость слоёв после прогона
/// и значения <see cref="DimensionThresholds"/>.
/// Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml; в файл пишутся только отличия от умолчаний.
/// Запись атомарная: временный файл, затем замена, чтобы обрыв не оставил битый XML.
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

    // WHY: снимок до первого Apply — только этот класс пишет в DimensionThresholds,
    // поэтому его статическая инициализация всегда видит значения из кода.
    private static readonly Dictionary<string, double> _defaults = ReadThresholds();

    public List<DimStepState> Steps { get; }

    public Dictionary<string, double> Values { get; }

    // Видимость после прогона: слой шага, категория «Размеры», категория «Помещения».
    public Dictionary<DimStep, bool> Shown { get; }

    public bool RoomsShown { get; set; }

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

    // WHY: `условие ? (int)x : double` имеет тип double, SetValue не распакует boxed double в int.
    internal static object TypedValue(Type type, double value)
    {
        if (type == typeof(int))
        {
            return (int)Math.Round(value);
        }

        return value;
    }

    // Порядок, включение шагов и пороги. Видимость не входит: её меняют без нового прогона.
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

    // Нет файла, битый XML — умолчания. Неизвестные и недопустимые значения пропускаются.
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

        // Порядок и включение по умолчанию не пишутся, как и пороги: файл без <Steps> берёт будущее умолчание.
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

    // Order в <Steps>: 3 — Дотягивание и Слияние поменялись местами; 2 — Слияние по умолчанию до Встречных.
    // Файл без Order хранит порядок ещё старше. Версия пишется только у отклонений от умолчания.
    private const int StepOrderVersion = 3;

    private const int OppositeAfterCrossMergeVersion = 2;

    // Версия порядка из файла; нет атрибута — 0.
    private static int OrderVersion(XElement steps)
        => int.TryParse((string?)steps.Attribute("Order"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int order)
            ? order
            : 0;

    // Старый файл хранил Встречные до Слияния как умолчание: один раз ставим их сразу за Слиянием.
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

    // Старый файл хранил Дотягивание до Слияния: один раз меняем их местами.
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

    // Shared — старое имя Встречных.
    private static string LegacyStepName(string? name)
        => name == "Shared" ? nameof(DimStep.Opposite) : name ?? string.Empty;

    // Порядок из файла. Нет Вложенных — вставляются сразу за Дотягиванием; старая перестановка ставит их между Слиянием и Дотягиванием.
    // Прочий новый шаг — включён, в конце списка до разделения групп.
    private static List<DimStepState>? ReadSteps(XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        // Gap — снятые Короткие. Если в файле есть Weight, Отсев встаёт на место Gap, а включение остаётся у Weight.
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
                && DimensionSettingsCatalog.IsMovable(step)
                && read.All(state => state.Step != step);
            if (known)
            {
                read.Add(new DimStepState(step, StepEnabled(stepElement)));
            }
        }

        foreach (DimStep step in DefaultOrder())
        {
            if (read.Any(state => state.Step == step))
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

        if (order < StepOrderVersion)
        {
            SwapExtendAndCrossMerge(read);
        }

        // Группа «комната» всегда перед «планом»: шаги одной комнаты не смешиваются со всем планом.
        return [.. read.Where(static state => DimensionSettingsCatalog.IsRoomStep(state.Step)), .. read.Where(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step))];
    }

    private static bool StepEnabled(XElement step)
        => !string.Equals((string?)step.Attribute("Enabled"), "false", StringComparison.OrdinalIgnoreCase);
}
