using System.Globalization;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>A bundled host-based family placed by the «Отверстие» mode.</summary>
/// <param name="FamilyName">Family name in the project (the .rfa file name without extension).</param>
/// <param name="IsWall">True for wall-hosted, false for floor-hosted.</param>
/// <param name="WidthParameters">Candidate instance lengths along the wall (floor: first plan axis); the first editable one is used.</param>
/// <param name="HeightParameters">Candidate instance lengths up the wall (floor: second plan axis); the first editable one is used.</param>
/// <param name="OriginAtBottom">Insertion point sits on the bottom edge of the opening (wall: up the wall) instead of its centre.</param>
internal sealed record HostedOpeningFamily(string FamilyName, bool IsWall, string[] WidthParameters, string[] HeightParameters, bool OriginAtBottom);


internal static class ClashOpeningHostedFamily
{
    private const double Tolerance = ClashOpeningSizing.Tolerance;
    private const double CubicFeetToCubicMeters = 0.028316846592;
    private const double CubicFeetToCubicDecimeters = 28.316846592;
    private const string FloorElevationParameter = "Отметка этажа";
    private static readonly string[] _floorOffsetParameters = ["BI_отметка_от_этажа"];
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningHostedFamily));

    // shortcut: parameter names and insertion points are guessed from names inside the .rfa files, not checked in Revit; fix here after a test placement.
    internal static readonly HostedOpeningFamily[] Families =
    [
        // Height: project families carry BI_высота (confirmed in Revit), the bundled .rfa ships BI_проем_высота; try both.
        new("(отверстие)в_стене_от_этажа_прямоугольное", IsWall: true,
            ["Ширина", "BI_проем_ширина", "BI_ширина"], ["BI_высота", "BI_проем_высота", "Высота", "Общая высота"], OriginAtBottom: true),
        new("(отверстие)в_перекрытии_от_нуля_прямоугольное", IsWall: false,
            ["Ширина", "BI_ширина"], ["Длина", "BI_высота"], OriginAtBottom: false),
    ];

    /// <summary>Picks a family the model has or the plugin ships (loaded on placement), so preview and execution agree.</summary>
    public static HostedOpeningFamily? Resolve(Document document, bool isWall) =>
        Families.FirstOrDefault(family => family.IsWall == isWall
            && (ClashOpeningFamilies.IsBundled(family.FamilyName) || FamilyHelper.FindFamily(document, family.FamilyName) is not null));

    public static HostedOpeningFamily? Describe(Element element) =>
        element is FamilyInstance instance ? Families.FirstOrDefault(family => family.FamilyName == instance.Symbol.FamilyName) : null;

    public static bool IsOnHost(Element element, ExistingTargetQuery query)
    {
        if (element is not FamilyInstance { Host: HostObject host } || host.Id != query.Host.Element.Id || Describe(element) is null)
        {
            return false;
        }

        // Older versions tagged even non-cutting instances. Their calculated box is not a hole.
        return query.Inserts.Value.Contains(element.Id)
            || (InstanceVoidCutUtils.IsVoidInstanceCuttingElement(element)
                && InstanceVoidCutUtils.InstanceVoidCutExists(host, element));
    }

    /// <summary>
    /// Places a new instance, or resizes and moves <paramref name="existing"/> in place, keeping its mark, tags and dimensions
    /// (type switched if needed). Runs inside the caller's transaction, together with the bundled family load.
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
                ?? throw new ClashOpeningException($"Не удалось разместить «{family.FamilyName}».");
        }
        return Fit(document, instance, level, family, frame, box, anchor);
    }

    private static FamilyInstance Fit(Document document, FamilyInstance instance, Level level, HostedOpeningFamily family, Transform frame, Box3D box, XYZ anchor)
    {
        SetLength(instance, family.WidthParameters, box.MaxX - box.MinX);
        SetLength(instance, family.HeightParameters, box.MaxY - box.MinY);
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
            throw new ClashOpeningException($"Нет точки вставки у «{family.FamilyName}».");
        }
        // Only shift in the opening plane: the host decides how deep the instance sits.
        using Transform toOpening = frame.Inverse;
        XYZ actual = toOpening.OfPoint(location.Point);
        XYZ shift = frame.OfVector(PlanarMath.Flatten(anchor - actual));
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

    /// <summary>Logs where the placed opening or family sits, whether it cut the host, and its workset and parameters.</summary>
    public static void LogState(Element created, Element host, ClashOpeningDecision.CutResult result, double hostVolumeBefore, double hostVolumeAfter)
    {
        double beforeM3 = hostVolumeBefore * CubicFeetToCubicMeters;
        double afterM3 = hostVolumeAfter * CubicFeetToCubicMeters;
        double deltaDm3 = (hostVolumeBefore - hostVolumeAfter) * CubicFeetToCubicDecimeters;

        FamilyInstance? family = created as FamilyInstance;
        string kind = family is not null ? family.Symbol.FamilyName : created.GetType().Name;
        string hostLabel = $"{ElementIdHelper.GetRaw(host.Id)} ({host.GetType().Name})";
        double hostWidthMm = host is Wall wall ? UnitManager.FootToWholeMm(wall.Width) : 0;
        string inHostInserts = DescribeHostInserts(host, created.Id);
        (bool isVoidCutter, bool voidCutHost, string cutTargets) = DescribeVoidCuts(host, created);

        string workset = DescribeWorkset(created.Document, created);
        string designOption = created.DesignOption?.Name ?? "main";

        string point = family?.Location is LocationPoint location
            ? ClashGeometryBounds.DescribeMm(location.Point)
            : "none";
        string box = ClashGeometryBounds.DescribeMm(ClashGeometryExtractor.TryGetHostBox(created));
        string instanceValues = family is not null ? FormatElementParameters(family) : "-";
        string typeValues = family is not null ? FormatElementParameters(family.Symbol) : "-";

        LogLevel level = result == ClashOpeningDecision.CutResult.Verified ? LogLevel.Information : LogLevel.Warning;
        _logger.Log(
            level,
            "Opening cut state: id={Id}, kind={Kind}, host={Host}, hostWidth={HostWidth} mm, hostVolume={BeforeM3:0.####}->{AfterM3:0.####} m3 (delta={DeltaDm3:0.##} dm3), result={Result}, inHostInserts={InHostInserts}, isVoidCutter={IsVoidCutter}, voidCutHost={VoidCutHost}, cutTargets=[{CutTargets}], workset={Workset}, designOption={DesignOption}, point={Point}, box={Box}; instance: {Instance}; type: {Type}",
            ElementIdHelper.GetRaw(created.Id),
            kind,
            hostLabel,
            hostWidthMm,
            beforeM3,
            afterM3,
            deltaDm3,
            result,
            inHostInserts,
            isVoidCutter,
            voidCutHost,
            cutTargets,
            workset,
            designOption,
            point,
            box,
            instanceValues,
            typeValues);
    }

    internal static string DescribeWorkset(Document document, Element element, View3D? view = null)
    {
        if (!document.IsWorkshared || element.WorksetId == WorksetId.InvalidWorksetId)
        {
            return "-";
        }
        using WorksetTable table = document.GetWorksetTable();
        using Workset? workset = table.GetWorkset(element.WorksetId);
        if (workset is null)
        {
            return element.WorksetId.IntegerValue.ToString(CultureInfo.InvariantCulture);
        }
        if (view is null)
        {
            return $"{workset.Name} (open={workset.IsOpen}, defaultVis={workset.IsVisibleByDefault})";
        }
        if (workset.Kind != WorksetKind.UserWorkset)
        {
            return $"{workset.Name} (kind={workset.Kind}, open={workset.IsOpen}, defaultVis={workset.IsVisibleByDefault})";
        }
        string viewVis;
        try
        {
            viewVis = view.GetWorksetVisibility(element.WorksetId).ToString();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            viewVis = "err";
        }
        return $"{workset.Name} (open={workset.IsOpen}, viewVis={viewVis}, defaultVis={workset.IsVisibleByDefault})";
    }

    private static string DescribeHostInserts(Element host, ElementId createdId)
    {
        if (host is not HostObject hostObject)
        {
            return "-";
        }
        try
        {
            return hostObject.FindInserts(true, true, true, true).Contains(createdId) ? "true" : "false";
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return "err";
        }
    }

    private static (bool IsVoidCutter, bool VoidCutHost, string CutTargets) DescribeVoidCuts(Element host, Element created)
    {
        try
        {
            bool isVoidCutter = InstanceVoidCutUtils.IsVoidInstanceCuttingElement(created);
            bool voidCutHost = InstanceVoidCutUtils.InstanceVoidCutExists(host, created);
            string targets = "-";
            if (isVoidCutter)
            {
                ICollection<ElementId> cutIds = InstanceVoidCutUtils.GetElementsBeingCut(created);
                targets = cutIds.Count == 0
                    ? "none"
                    : string.Join(", ", cutIds.Select(ElementIdHelper.GetRaw));
            }
            return (isVoidCutter, voidCutHost, targets);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return (false, false, "err");
        }
    }

    private static string FormatElementParameters(Element element)
    {
        using ParameterSet parameters = element.Parameters;
        return string.Join("; ", parameters.Cast<Parameter>()
            .Where(parameter => parameter.StorageType is StorageType.Double or StorageType.Integer)
            .Select(parameter => $"{parameter.Definition.Name}={parameter.AsValueString() ?? parameter.AsInteger().ToString(CultureInfo.InvariantCulture)}{(parameter.IsReadOnly ? " (ro)" : "")}")
            .OrderBy(text => text, StringComparer.Ordinal));
    }

    public static Box3D? ReadBox(FamilyInstance instance, Transform frame, Transform toOpening, (double Min, double Max) depth)
    {
        if (Describe(instance) is not { } family || instance.Location is not LocationPoint point)
        {
            return null;
        }
        // A floor opening turned by 90° is the same rectangle with its sides swapped.
        bool swapped = !family.IsWall && instance.HandOrientation.CrossProduct(frame.BasisX).GetLength() > Tolerance;
        if (swapped && instance.HandOrientation.CrossProduct(frame.BasisY).GetLength() > Tolerance)
        {
            return null;
        }

        double width = ReadLength(instance, swapped ? family.HeightParameters : family.WidthParameters);
        double height = ReadLength(instance, swapped ? family.WidthParameters : family.HeightParameters);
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

    // Null for a floor family or a wall family without the parameter: there the insertion point itself carries the position.
    private static Parameter? FloorOffset(FamilyInstance instance, HostedOpeningFamily family) =>
        family.IsWall ? FindEditableLength(instance, _floorOffsetParameters) : null;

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
                && (parameter.IsShared || !IsProjectBound(projectBindings, instance, parameter)))];
            if (candidates.Length > 1)
            {
                candidates = [.. candidates.Where(parameter => !IsProjectBound(projectBindings, instance, parameter))];
            }
            if (candidates.Length == 1)
            {
                return candidates[0];
            }
        }
        return null;
    }

    private static bool IsProjectBound(BindingMap bindings, FamilyInstance instance, Parameter parameter)
    {
        try
        {
            return bindings.Contains(parameter.Definition);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(
                ex,
                "Parameter binding lookup failed: family={Family}, type={Type}, parameter={Parameter}, shared={Shared}, storage={Storage}",
                instance.Symbol.FamilyName,
                instance.Symbol.Name,
                parameter.Definition.Name,
                parameter.IsShared,
                parameter.StorageType);
            // Revit throws for a definition that is not a valid map key (e.g. a built-in or family-only one); such a parameter is not project-bound.
            return false;
        }
    }

    internal static void SetLength(FamilyInstance instance, string[] names, double value)
    {
        Parameter parameter = FindEditableLength(instance, names)
            ?? throw new ClashOpeningException($"В «{instance.Symbol.FamilyName}» нет параметра: {string.Join(", ", names)}.")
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
                : IsProjectBound(projectBindings, instance, parameter) ? "project-bound"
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
