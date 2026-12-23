using System.Globalization;
using System.IO;
using System.Xml.Linq;
using CommonUtils.FileSystem;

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
    double MaxTrimMm = 1000,
    double MaxClashDiagonalMm = 1500,
    double MaxOpeningDiagonalMm = 3000,
    double MaxCorrectionMm = 150,
    double MinHostThicknessMm = 100,
    double DuplicatePercent = 95)
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "Settings",
        "ClashOpening.xml");

    private const string RootName = "ClashOpeningSettings";

    public double GetClearanceMm(ClashOpeningServiceKind kind) => kind switch
    {
        ClashOpeningServiceKind.Duct or ClashOpeningServiceKind.Equipment => DuctClearanceMm,
        ClashOpeningServiceKind.Tray => TrayClearanceMm,
        _ => PipeClearanceMm,
    };

    public ClashOpeningMode ResolveMode(bool hostIsLocal) =>
        hostIsLocal ? LocalHostMode : ClashOpeningMode.Task;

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
        MaxClashDiagonalMm = Clamp(MaxClashDiagonalMm, 0, 10_000),
        MaxOpeningDiagonalMm = Clamp(MaxOpeningDiagonalMm, 0, 10_000),
        MaxCorrectionMm = Clamp(MaxCorrectionMm, 0, 10_000),
        MinHostThicknessMm = Clamp(MinHostThicknessMm, 0, 10_000),
        DuplicatePercent = Clamp(DuplicatePercent, 50, 100),
        WallSymbolName = WallSymbolName ?? "",
        FloorSymbolName = FloorSymbolName ?? "",
    };

    public static ClashOpeningSettings Load(string? path = null)
    {
        string targetPath = path ?? FilePath;
        if (!File.Exists(targetPath))
        {
            return new ClashOpeningSettings();
        }

        try
        {
            XDocument document = XDocument.Load(targetPath);
            XElement? root = document.Root;
            if (root is null || root.Name != RootName)
            {
                return new ClashOpeningSettings();
            }

            var defaults = new ClashOpeningSettings();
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
                MaxClashDiagonalMm: ReadDouble(root, nameof(MaxClashDiagonalMm), defaults.MaxClashDiagonalMm),
                MaxOpeningDiagonalMm: ReadDouble(root, nameof(MaxOpeningDiagonalMm), defaults.MaxOpeningDiagonalMm),
                MaxCorrectionMm: ReadDouble(root, nameof(MaxCorrectionMm), defaults.MaxCorrectionMm),
                MinHostThicknessMm: ReadDouble(root, nameof(MinHostThicknessMm), defaults.MinHostThicknessMm),
                DuplicatePercent: ReadDouble(root, nameof(DuplicatePercent), defaults.DuplicatePercent));
            return loaded.Sanitize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return new ClashOpeningSettings();
        }
    }

    public void Save(string? path = null)
    {
        ClashOpeningSettings clean = Sanitize();
        string targetPath = path ?? FilePath;
        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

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
            new XElement(nameof(MaxClashDiagonalMm), clean.MaxClashDiagonalMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MaxOpeningDiagonalMm), clean.MaxOpeningDiagonalMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MaxCorrectionMm), clean.MaxCorrectionMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(MinHostThicknessMm), clean.MinHostThicknessMm.ToString(CultureInfo.InvariantCulture)),
            new XElement(nameof(DuplicatePercent), clean.DuplicatePercent.ToString(CultureInfo.InvariantCulture)));

        var document = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        // Write a temp file and swap it in: a crash mid-save must not leave a cut-off settings file.
        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            document.Save(tempPath);
            FileCleaner.MoveOver(tempPath, targetPath);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tempPath);
        }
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
