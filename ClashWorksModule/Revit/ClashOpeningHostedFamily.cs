using System.Globalization;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>A bundled host-based family placed by the «Отверстие» mode.</summary>
/// <param name="FamilyName">Family name in the project (the .rfa file name without extension).</param>
/// <param name="IsWall">True for wall-hosted, false for floor-hosted.</param>
/// <param name="IsRound">Round opening: <paramref name="WidthParameters"/> hold the diameter, <paramref name="HeightParameters"/> are ignored.</param>
/// <param name="WidthParameters">Candidate instance lengths along the wall (floor: first plan axis); the first editable one is used.</param>
/// <param name="HeightParameters">Candidate instance lengths up the wall (floor: second plan axis); the first editable one is used.</param>
/// <param name="OriginAtBottom">Insertion point sits on the bottom edge of the opening (wall: up the wall) instead of its centre.</param>
internal sealed record HostedOpeningFamily(string FamilyName, bool IsWall, bool IsRound, string[] WidthParameters, string[] HeightParameters, bool OriginAtBottom);

internal static class ClashOpeningHostedFamily
{
    private const double Tolerance = ClashOpeningSizing.Tolerance;
    private const string FloorElevationParameter = "Отметка этажа";
    private static readonly string[] _floorOffsetParameters = ["BI_отметка_от_этажа"];
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningHostedFamily));

    // shortcut: parameter names and insertion points are guessed from names inside the .rfa files, not checked in Revit; fix here after a test placement.
    internal static readonly HostedOpeningFamily[] Families =
    [
        // Height: project families carry BI_высота (confirmed in Revit), the bundled .rfa ships BI_проем_высота; try both.
        new("(отверстие)в_стене_от_этажа_прямоугольное", IsWall: true, IsRound: false,
            ["Ширина", "BI_проем_ширина", "BI_ширина"], ["BI_высота", "BI_проем_высота", "Высота", "Общая высота"], OriginAtBottom: true),
        new("(отверстие)в_стене_от_этажа_круглое", IsWall: true, IsRound: true,
            ["Диаметр", "BI_диаметр"], [], OriginAtBottom: false),
        new("(отверстие)в_перекрытии_от_нуля_прямоугольное", IsWall: false, IsRound: false,
            ["Ширина", "BI_ширина"], ["Длина", "BI_высота"], OriginAtBottom: false),
    ];

    /// <summary>Picks a family the model has or the plugin ships (loaded on placement), so preview and execution agree; round only when asked.</summary>
    public static HostedOpeningFamily? Resolve(Document document, bool isWall, bool preferRound)
    {
        HostedOpeningFamily[] available = [.. Families.Where(family => family.IsWall == isWall
            && (ClashOpeningFamilies.IsBundled(family.FamilyName) || FamilyHelper.FindFamily(document, family.FamilyName) is not null))];
        return (preferRound ? available.FirstOrDefault(family => family.IsRound) : null)
            ?? available.FirstOrDefault(family => !family.IsRound);
    }

    public static HostedOpeningFamily? Describe(Element element) =>
        element is FamilyInstance instance ? Families.FirstOrDefault(family => family.FamilyName == instance.Symbol.FamilyName) : null;

    public static bool IsOnHost(Element element, ElementId hostId) =>
        element is FamilyInstance { Host: { } host } && host.Id == hostId && Describe(element) is not null;

    /// <summary>
    /// Places a new instance, or resizes and moves <paramref name="existing"/> in place, keeping its mark, tags and dimensions
    /// (type or shape switched if needed). Runs inside the caller's transaction, together with the bundled family load.
    /// </summary>
    public static FamilyInstance Apply(Document document, FamilyInstance? existing, Element host, Level level, HostedOpeningFamily family, Transform frame, Box3D box, (double Min, double Max) depth)
    {
        Family revitFamily = ClashOpeningFamilies.EnsureLoaded(document, family.FamilyName)
            ?? throw new ClashOpeningException($"Загрузите семейство «{family.FamilyName}».");
        FamilySymbol symbol = ResolveSymbol(document, revitFamily, family, level);
        if (!symbol.IsActive)
        {
            symbol.Activate();
            document.Regenerate();
        }

        XYZ anchor = Anchor(family, box, depth);
        FamilyInstance instance;
        if (existing is not null)
        {
            instance = existing;
            if (instance.Symbol.Id != symbol.Id)
            {
                instance.Symbol = symbol;
            }
        }
        else
        {
            instance = (host is Wall
                ? document.Create.NewFamilyInstance(frame.OfPoint(anchor), symbol, host, level, StructuralType.NonStructural)
                : document.Create.NewFamilyInstance(frame.OfPoint(anchor), symbol, host, StructuralType.NonStructural))
                ?? throw new ClashOpeningException($"Revit не смог разместить семейство «{family.FamilyName}».");
        }
        return Fit(document, instance, level, family, frame, box, anchor);
    }

    private static FamilyInstance Fit(Document document, FamilyInstance instance, Level level, HostedOpeningFamily family, Transform frame, Box3D box, XYZ anchor)
    {
        SetLength(instance, family.WidthParameters, box.MaxX - box.MinX);
        if (!family.IsRound)
        {
            SetLength(instance, family.HeightParameters, box.MaxY - box.MinY);
        }
        if (FloorOffset(instance, family) is { } offset)
        {
            // Such a family cuts at insertion point + offset: the point goes to the floor, the offset carries the height.
            double floor = level.ProjectElevation - frame.Origin.Z;
            _ = offset.Set(anchor.Y - floor);
            anchor = new XYZ(anchor.X, floor, anchor.Z);
        }
        document.Regenerate();

        double turned = 0;
        if (!family.IsWall)
        {
            turned = instance.HandOrientation.AngleOnPlaneTo(frame.BasisX, XYZ.BasisZ);
            if (Math.Abs(turned) > Tolerance)
            {
                using Line axis = Line.CreateUnbound(frame.OfPoint(anchor), XYZ.BasisZ);
                ElementTransformUtils.RotateElement(document, instance.Id, axis, turned);
            }
        }

        if (instance.Location is not LocationPoint location)
        {
            throw new ClashOpeningException($"У семейства «{family.FamilyName}» нет точки вставки.");
        }
        // Only shift in the opening plane: the host decides how deep the instance sits.
        using Transform toOpening = frame.Inverse;
        XYZ actual = toOpening.OfPoint(location.Point);
        XYZ shift = frame.OfVector(new XYZ(anchor.X - actual.X, anchor.Y - actual.Y, 0));
        // Written before the opening is checked: how far the insertion point has to move to the anchor.
        _logger.LogInformation("Opening family placed: id={Id}, family={Family}, type={Type}, turned={Turned}, shift={Shift} mm",
            ElementIdHelper.GetRaw(instance.Id), family.FamilyName, instance.Symbol.Name,
            ClashGeometryBounds.DescribeDeg(turned), ClashGeometryBounds.DescribeMm(shift));
        if (shift.GetLength() > Tolerance)
        {
            ElementTransformUtils.MoveElement(document, instance.Id, shift);
        }
        return instance;
    }

    /// <summary>Logs where the placed instance sits and what its parameters hold; the line survives a rolled back transaction.</summary>
    // shortcut: diagnostic for families whose void position is not confirmed in Revit; remove once the cut works.
    public static void LogState(FamilyInstance instance)
    {
        static string Values(Element element)
        {
            using ParameterSet parameters = element.Parameters;
            return string.Join("; ", parameters.Cast<Parameter>()
                .Where(parameter => parameter.StorageType is StorageType.Double or StorageType.Integer)
                .Select(parameter => $"{parameter.Definition.Name}={parameter.AsValueString() ?? parameter.AsInteger().ToString(CultureInfo.InvariantCulture)}{(parameter.IsReadOnly ? " (ro)" : "")}")
                .OrderBy(text => text, StringComparer.Ordinal));
        }

        _logger.LogInformation("Opening family state: id={Id}, point={Point}, box={Box}, hostWidth={HostWidth} mm; instance: {Instance}; type: {Type}",
            ElementIdHelper.GetRaw(instance.Id),
            instance.Location is LocationPoint location ? ClashGeometryBounds.DescribeMm(location.Point) : "none",
            ClashGeometryBounds.DescribeMm(ClashGeometryExtractor.TryGetHostBox(instance)),
            instance.Host is Wall wall ? UnitManager.FootToWholeMm(wall.Width) : 0,
            Values(instance), Values(instance.Symbol));
    }

    public static Box3D? ReadBox(FamilyInstance instance, Transform frame, Transform toOpening, (double Min, double Max) depth)
    {
        if (Describe(instance) is not { } family || instance.Location is not LocationPoint point)
        {
            return null;
        }
        if (!family.IsWall && instance.HandOrientation.CrossProduct(frame.BasisX).GetLength() > Tolerance)
        {
            return null;
        }

        double width = ReadLength(instance, family.WidthParameters);
        double height = family.IsRound ? width : ReadLength(instance, family.HeightParameters);
        if (!(width > 0 && height > 0))
        {
            return null;
        }
        XYZ local = toOpening.OfPoint(point.Point);
        double minY = local.Y + (FloorOffset(instance, family)?.AsDouble() ?? 0) - BottomToOrigin(family, height);
        return new Box3D(local.X - width / 2, minY, depth.Min, local.X + width / 2, minY + height, depth.Max);
    }

    private static XYZ Anchor(HostedOpeningFamily family, Box3D box, (double Min, double Max) depth) =>
        new((box.MinX + box.MaxX) / 2, box.MinY + BottomToOrigin(family, box.MaxY - box.MinY), (depth.Min + depth.Max) / 2);

    // One rule for placing (Anchor) and reading back (ReadBox), so the two cannot drift apart.
    private static double BottomToOrigin(HostedOpeningFamily family, double height) => family.OriginAtBottom ? 0 : height / 2;

    // Null for a family without the parameter: there the insertion point itself carries the height.
    private static Parameter? FloorOffset(FamilyInstance instance, HostedOpeningFamily family) =>
        family.OriginAtBottom ? FindEditableLength(instance, _floorOffsetParameters) : null;

    /// <summary>Wall types are per floor elevation («(отверстие)отметка_3.300»); a missing one is duplicated, never an existing type rewritten.</summary>
    private static FamilySymbol ResolveSymbol(Document document, Family revitFamily, HostedOpeningFamily family, Level level)
    {
        FamilySymbol[] symbols = [.. FamilyHelper.GetSymbols(revitFamily)];
        if (!family.IsWall || symbols[0].FindParameter(FloorElevationParameter) is null)
        {
            return symbols[0];
        }

        FamilySymbol? match = symbols.FirstOrDefault(symbol =>
            symbol.FindParameter(FloorElevationParameter) is { StorageType: StorageType.Double } parameter
            && Math.Abs(parameter.AsDouble() - level.Elevation) <= UnitManager.MmToFoot(0.5));
        if (match is not null)
        {
            return match;
        }

        // A same-name type holds another elevation (it did not match above): pick a free name instead of changing its instances.
        string baseName = string.Format(CultureInfo.InvariantCulture, "(отверстие)отметка_{0:0.000}", UnitManager.FootToMm(level.Elevation) / 1000);
        string name = baseName;
        for (int suffix = 2; symbols.Any(symbol => symbol.Name == name); suffix++)
        {
            name = $"{baseName} ({suffix})";
        }
        var created = (FamilySymbol)symbols[0].Duplicate(name);
        _ = created.FindParameter(FloorElevationParameter)?.Set(level.Elevation);
        _logger.LogInformation("Duplicated type {Type} of family {Family} for level {Level}", name, family.FamilyName, level.Name);
        return created;
    }

    // Set and read go through the same lookup, so a stored size is read back from the parameter that was written.
    // A bound non-shared project parameter never drives the cut. A shared family parameter that the project also binds
    // (e.g. for schedules) is the same parameter and is kept; among several matches the unbound one wins; an ambiguous name is skipped.
    private static Parameter? FindEditableLength(FamilyInstance instance, string[] names)
    {
        using BindingMap projectBindings = instance.Document.ParameterBindings;
        foreach (string name in names)
        {
            Parameter[] candidates = [.. instance.GetParameters(name).Where(parameter =>
                parameter is { StorageType: StorageType.Double, IsReadOnly: false }
                && (parameter.IsShared || !projectBindings.Contains(parameter.Definition)))];
            if (candidates.Length > 1)
            {
                candidates = [.. candidates.Where(parameter => !projectBindings.Contains(parameter.Definition))];
            }
            if (candidates.Length == 1)
            {
                return candidates[0];
            }
        }
        return null;
    }

    internal static void SetLength(FamilyInstance instance, string[] names, double value)
    {
        Parameter parameter = FindEditableLength(instance, names)
            ?? throw new ClashOpeningException($"В семействе «{instance.Symbol.FamilyName}» нет редактируемого параметра экземпляра: {string.Join(", ", names)}.")
            {
                Details = DescribeLengths(instance, names)
            };
        _ = parameter.Set(value);
    }

    /// <summary>
    /// What the log adds to the rejection: each candidate name with what kept it from being taken, then the lengths the
    /// instance does let the plugin edit, so that one line names the parameter to map.
    /// </summary>
    private static string DescribeLengths(FamilyInstance instance, string[] names)
    {
        using BindingMap projectBindings = instance.Document.ParameterBindings;
        string Traits(Parameter parameter)
        {
            string state = parameter.IsReadOnly ? "read-only"
                : parameter.IsShared ? "shared"
                : projectBindings.Contains(parameter.Definition) ? "project-bound"
                : "editable";
            return $"{parameter.StorageType}, {state}";
        }

        var text = new StringBuilder($"type {instance.Symbol.Name}. Candidates:");
        foreach (string name in names)
        {
            Parameter[] found = [.. instance.GetParameters(name)];
            text.Append(found.Length == 0
                ? $" {name} = not on the instance;"
                : $" {name} = {string.Join(" / ", found.Select(parameter => Traits(parameter)))};");
        }

        using ParameterSet parameters = instance.Parameters;
        text.Append(" Editable lengths:");
        foreach (Parameter parameter in parameters)
        {
            if (parameter is { StorageType: StorageType.Double, IsReadOnly: false })
            {
                text.Append(' ').Append(parameter.Definition.Name).Append(';');
            }
        }

        return text.ToString();
    }

    private static double ReadLength(FamilyInstance instance, string[] names) =>
        FindEditableLength(instance, names)?.AsDouble() ?? double.NaN;
}
