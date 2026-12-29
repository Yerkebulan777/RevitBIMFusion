using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace ClashWorksModule.Core;

internal enum ClashOpeningMode
{
    Opening,
    Task,
}

internal enum ClashOpeningServiceKind
{
    Pipe,
    Duct,
    Tray,
    Equipment,

    /// <summary>An opening task drawn in a link: the opening is made to its size.</summary>
    Task,
}

internal enum ClashOpeningActionKind
{
    Create,
    Update,
    Merge,
    AlreadyCurrent,
}

internal sealed record ClashOpeningSettings(
    double PipeClearanceMm = 50,
    double DuctClearanceMm = 50,
    double TrayClearanceMm = 50,
    double SizeStepMm = 10,
    double ElevationStepMm = 5,
    double MergeGapMm = 150,
    ClashOpeningMode LocalHostMode = ClashOpeningMode.Opening,
    string WallSymbolName = "",
    string FloorSymbolName = "",
    bool AutoFixMarkResolved = true,
    double MaxTrimMm = 1500,
    double MaxOpeningDiagonalMm = 1500,
    double MaxExcessFactor = 3,
    double MinHostThicknessMm = 100,
    double DuplicatePercent = 95,
    double MinOpeningDiagonalMm = 150,
    double WallEdgeMarginMm = 1000,
    double FloorEdgeMarginMm = 0)
{
    internal static readonly string FilePath = ClashSettingsFile.PathOf("ClashOpening.xml");

    private const string RootName = "ClashOpeningSettings";

    public double MaxClearanceMm => Math.Max(PipeClearanceMm, Math.Max(DuctClearanceMm, TrayClearanceMm));

    /// <summary>How much larger than needed, per side, an existing opening may be and still be made smaller.
    /// Counted from the clearance of the services in the clash; a link task has none of its own, then the largest one.</summary>
    public double GetMaxExcessMm(IReadOnlyCollection<ClashOpeningServiceKind> kinds)
    {
        double[] clearances = [.. kinds.Where(kind => kind != ClashOpeningServiceKind.Task).Select(GetClearanceMm)];
        return MaxExcessFactor * (clearances.Length > 0 ? clearances.Max() : MaxClearanceMm);
    }

    /// <summary>How far from the clash point an isolated view keeps the local elements: three merge gaps.</summary>
    public double IsolationRadiusMm => MergeGapMm * 3;

    public double GetClearanceMm(ClashOpeningServiceKind kind) => kind switch
    {
        ClashOpeningServiceKind.Duct or ClashOpeningServiceKind.Equipment => DuctClearanceMm,
        ClashOpeningServiceKind.Tray => TrayClearanceMm,
        ClashOpeningServiceKind.Task => 0,
        _ => PipeClearanceMm,
    };

    public ClashOpeningMode ResolveMode(bool hostIsLocal) =>
        hostIsLocal ? LocalHostMode : ClashOpeningMode.Task;

    /// <summary>How far an opening keeps from the outer edges of its host; 0 turns the rule off.</summary>
    public double GetEdgeMarginMm(bool isWall) => isWall ? WallEdgeMarginMm : FloorEdgeMarginMm;

    public string GetPreferredSymbolName(bool isWall) =>
        isWall ? WallSymbolName : FloorSymbolName;

    public ClashOpeningSettings WithPreferredSymbolName(bool isWall, string symbolName) =>
        isWall ? this with { WallSymbolName = symbolName } : this with { FloorSymbolName = symbolName };

    public ClashOpeningSettings Sanitize() => this with
    {
        PipeClearanceMm = Clamp(PipeClearanceMm, 0, 10_000),
        DuctClearanceMm = Clamp(DuctClearanceMm, 0, 10_000),
        TrayClearanceMm = Clamp(TrayClearanceMm, 0, 10_000),
        SizeStepMm = Clamp(SizeStepMm, 1, 10_000),
        ElevationStepMm = Clamp(ElevationStepMm, 0, 10_000),
        MergeGapMm = Clamp(MergeGapMm, 0, 10_000),
        MaxTrimMm = Clamp(MaxTrimMm, 0, 10_000),
        MaxOpeningDiagonalMm = Clamp(MaxOpeningDiagonalMm, 0, 10_000),
        MaxExcessFactor = Clamp(MaxExcessFactor, 0, 10_000),
        MinHostThicknessMm = Clamp(MinHostThicknessMm, 0, 10_000),
        DuplicatePercent = Clamp(DuplicatePercent, 50, 100),
        MinOpeningDiagonalMm = Clamp(MinOpeningDiagonalMm, 0, 10_000),
        WallEdgeMarginMm = Clamp(WallEdgeMarginMm, 0, 10_000),
        FloorEdgeMarginMm = Clamp(FloorEdgeMarginMm, 0, 10_000),
        WallSymbolName = WallSymbolName ?? "",
        FloorSymbolName = FloorSymbolName ?? "",
    };

    public static ClashOpeningSettings Load(string? path = null)
    {
        if (ClashSettingsFile.Load(path ?? FilePath, RootName) is not { } root)
        {
            return new ClashOpeningSettings();
        }

        var defaults = new ClashOpeningSettings();
        // Older files may specify just one limit. Keep that limit and use a compatible default for the other.
        double maxDiagonal = ReadDouble(root, nameof(MaxOpeningDiagonalMm), defaults.MaxOpeningDiagonalMm);
        double minDiagonal = ReadDouble(root, nameof(MinOpeningDiagonalMm),
            maxDiagonal < defaults.MinOpeningDiagonalMm ? 0 : defaults.MinOpeningDiagonalMm);
        if (root.Element(nameof(MaxOpeningDiagonalMm)) is null)
        {
            maxDiagonal = Math.Max(maxDiagonal, minDiagonal);
        }
        var loaded = new ClashOpeningSettings(
            PipeClearanceMm: ReadDouble(root, nameof(PipeClearanceMm), defaults.PipeClearanceMm),
            DuctClearanceMm: ReadDouble(root, nameof(DuctClearanceMm), defaults.DuctClearanceMm),
            TrayClearanceMm: ReadDouble(root, nameof(TrayClearanceMm), defaults.TrayClearanceMm),
            SizeStepMm: ReadDouble(root, nameof(SizeStepMm), defaults.SizeStepMm),
            ElevationStepMm: ReadDouble(root, nameof(ElevationStepMm), defaults.ElevationStepMm),
            MergeGapMm: ReadDouble(root, nameof(MergeGapMm), defaults.MergeGapMm),
            LocalHostMode: ReadMode(root, nameof(LocalHostMode), defaults.LocalHostMode),
            WallSymbolName: root.Element(nameof(WallSymbolName))?.Value ?? defaults.WallSymbolName,
            FloorSymbolName: root.Element(nameof(FloorSymbolName))?.Value ?? defaults.FloorSymbolName,
            AutoFixMarkResolved: ReadBool(root, nameof(AutoFixMarkResolved), defaults.AutoFixMarkResolved),
            MaxTrimMm: ReadDouble(root, nameof(MaxTrimMm), defaults.MaxTrimMm),
            MaxOpeningDiagonalMm: maxDiagonal,
            MaxExcessFactor: ReadDouble(root, nameof(MaxExcessFactor), defaults.MaxExcessFactor),
            MinHostThicknessMm: ReadDouble(root, nameof(MinHostThicknessMm), defaults.MinHostThicknessMm),
            DuplicatePercent: ReadDouble(root, nameof(DuplicatePercent), defaults.DuplicatePercent),
            MinOpeningDiagonalMm: minDiagonal,
            WallEdgeMarginMm: ReadDouble(root, nameof(WallEdgeMarginMm), defaults.WallEdgeMarginMm),
            FloorEdgeMarginMm: ReadDouble(root, nameof(FloorEdgeMarginMm), defaults.FloorEdgeMarginMm));
        return loaded.Sanitize();
    }

    public void Save(string? path = null)
    {
        ClashOpeningSettings clean = Sanitize();
        var root = new XElement(
            RootName,
            new XElement(nameof(PipeClearanceMm), clean.PipeClearanceMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(DuctClearanceMm), clean.DuctClearanceMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(TrayClearanceMm), clean.TrayClearanceMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(SizeStepMm), clean.SizeStepMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(ElevationStepMm), clean.ElevationStepMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MergeGapMm), clean.MergeGapMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(LocalHostMode), clean.LocalHostMode.ToString()),
            new XElement(nameof(WallSymbolName), clean.WallSymbolName),
            new XElement(nameof(FloorSymbolName), clean.FloorSymbolName),
            new XElement(nameof(AutoFixMarkResolved), clean.AutoFixMarkResolved.ToString()),
            new XElement(nameof(MaxTrimMm), clean.MaxTrimMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MaxOpeningDiagonalMm), clean.MaxOpeningDiagonalMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MaxExcessFactor), clean.MaxExcessFactor.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MinHostThicknessMm), clean.MinHostThicknessMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(DuplicatePercent), clean.DuplicatePercent.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MinOpeningDiagonalMm), clean.MinOpeningDiagonalMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(WallEdgeMarginMm), clean.WallEdgeMarginMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(FloorEdgeMarginMm), clean.FloorEdgeMarginMm.ToString(CultureInfo.InvariantCulture)));

        ClashSettingsFile.Save(root, path ?? FilePath);
    }

    private static double Clamp(double value, double min, double max) =>
        double.IsNaN(value) || double.IsInfinity(value) ? min : Math.Min(max, Math.Max(min, value));

    private static double ReadDouble(XElement root, string name, double fallback)
    {
        string? text = root.Element(name)?.Value;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
    }

    private static ClashOpeningMode ReadMode(XElement root, string name, ClashOpeningMode fallback)
    {
        string? text = root.Element(name)?.Value;
        return Enum.TryParse(text, ignoreCase: true, out ClashOpeningMode value) && Enum.IsDefined(typeof(ClashOpeningMode), value)
            ? value
            : fallback;
    }

    private static bool ReadBool(XElement root, string name, bool fallback)
    {
        string? text = root.Element(name)?.Value;
        return bool.TryParse(text, out bool value) ? value : fallback;
    }
}
