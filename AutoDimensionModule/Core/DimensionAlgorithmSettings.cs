using CommonUtils.FileSystem;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;

namespace AutoDimensionModule.Core;

internal readonly record struct DimStepState(DimStep Step, bool Enabled);

/// <summary>
/// Настройки алгоритма AUTODIM: порядок и включение шагов 04–13 и значения <see cref="DimensionThresholds"/>.
/// Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml; в файл пишутся только отличия от умолчаний.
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

    private DimensionAlgorithmSettings(List<DimStepState> steps, Dictionary<string, double> values)
    {
        Steps = steps;
        Values = values;
    }

    public static DimensionAlgorithmSettings CreateDefault()
    {
        var steps = new List<DimStepState>();
        foreach (DimStep step in DefaultOrder())
        {
            steps.Add(new DimStepState(step, Enabled: true));
        }

        return new DimensionAlgorithmSettings(steps, new Dictionary<string, double>(_defaults, StringComparer.Ordinal));
    }

    public static double DefaultOf(string name) => _defaults[name];

    public IEnumerable<DimStepState> StepsOf(bool roomScope)
        => Steps.Where(state => DimensionSettingsCatalog.IsRoomStep(state.Step) == roomScope);

    public void Apply()
    {
        foreach (KeyValuePair<string, double> pair in Values)
        {
            PropertyInfo property = _properties[pair.Key];
            object value = property.PropertyType == typeof(int) ? (int)Math.Round(pair.Value) : pair.Value;
            property.SetValue(null, value);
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

        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = DirectoryLocator.EnsureCreated(directory);
            }

            new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement(RootName, steps, thresholds)).Save(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static DimStep[] DefaultOrder() => [.. DimensionSettingsCatalog.RoomSteps, .. DimensionSettingsCatalog.PlanSteps];

    private static Dictionary<string, double> ReadThresholds()
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            values[info.Name] = Convert.ToDouble(_properties[info.Name].GetValue(null), CultureInfo.InvariantCulture);
        }

        return values;
    }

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

    // Порядок из файла; шаг, которого там нет (новый в коде), — включён, в конце своей группы.
    private static List<DimStepState>? ReadSteps(XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        var read = new List<DimStepState>();
        foreach (XElement stepElement in element.Elements("Step"))
        {
            bool known = Enum.TryParse((string?)stepElement.Attribute("Name"), out DimStep step)
                && DimensionSettingsCatalog.IsMovable(step)
                && read.All(state => state.Step != step);
            if (known)
            {
                bool enabled = !string.Equals((string?)stepElement.Attribute("Enabled"), "false", StringComparison.OrdinalIgnoreCase);
                read.Add(new DimStepState(step, enabled));
            }
        }

        foreach (DimStep step in DefaultOrder())
        {
            if (read.All(state => state.Step != step))
            {
                read.Add(new DimStepState(step, Enabled: true));
            }
        }

        // Группа «комната» всегда перед «планом»: шаги одной комнаты не смешиваются со всем планом.
        return [.. read.Where(static state => DimensionSettingsCatalog.IsRoomStep(state.Step)), .. read.Where(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step))];
    }
}
