using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace SiteLayout.Services;

public class MassCreationService(ILogger<MassCreationService> logger)
{
    private const string MassTemplateKeyword = "формообразующий элемент";
    private readonly ILogger<MassCreationService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private static readonly Regex LevelNameRegex = new(@"^(?:Уровень|Level)\s*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public FamilyInstance? CreateMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel, View? activeView = null)
    {
        _logger.LogInformation("Starting site layout mass creation with {CurveCount} boundary curves", boundaryCurves.Count);
        
        string templatePath = GetMassTemplatePathOrThrow(doc.Application);

        Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

        try
        {
            CreateMassGeometry(familyDoc, boundaryCurves, parameters);

            Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());
            FamilyInstance? massInstance = PlaceMassInstance(doc, family, baseLevel);

            if (activeView is not null)
            {
                EnableMassVisibility(doc, activeView);
            }

            if (massInstance is not null)
            {
                CreateLevelsAndMassFloors(doc, massInstance, parameters);
            }
            else
            {
                _logger.LogWarning("Mass instance was not created");
            }

            return massInstance;
        }
        finally
        {
            _ = familyDoc.Close(false);
            _logger.LogInformation("Closed family document");
        }
    }

    public void ApplySiteLayoutToExistingMass(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters, View? activeView = null)
    {
        ArgumentNullException.ThrowIfNull(doc, nameof(doc));
        ArgumentNullException.ThrowIfNull(parameters, nameof(parameters));
        ArgumentNullException.ThrowIfNull(massInstance, nameof(massInstance));
        
        _logger.LogInformation("Applying site layout to existing mass {MassId}", massInstance.Id);
        
        if (activeView is not null)
        {
            EnableMassVisibility(doc, activeView);
        }

        CreateLevelsAndMassFloors(doc, massInstance, parameters);
    }

    private string GetMassTemplatePathOrThrow(Autodesk.Revit.ApplicationServices.Application app)
    {
        string templatePath = FindMassTemplatePath(app);

        if (string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath))
        {
            _logger.LogError("Mass template not found. Search path: {TemplatePath}", app.FamilyTemplatePath);
            throw new Exception("Шаблон формообразующего элемента не найден.");
        }

        _logger.LogDebug("Mass template found at {TemplatePath}", templatePath);
        return templatePath;
    }

    private static string FindMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app)
    {
        string templateFolder = app.FamilyTemplatePath;

        if (string.IsNullOrWhiteSpace(templateFolder) || !Directory.Exists(templateFolder))
        {
            return string.Empty;
        }

        DirectoryInfo templateDirectory = new(templateFolder);
        DirectoryInfo? rootDirectory = templateDirectory.Parent;

        if (rootDirectory is null)
        {
            return string.Empty;
        }

        string[] familyFiles = Directory.GetFiles(rootDirectory.FullName, "*.rft", SearchOption.AllDirectories);

        return familyFiles.FirstOrDefault(f => f.IndexOf(MassTemplateKeyword, StringComparison.OrdinalIgnoreCase) >= 0) ?? string.Empty;
    }

    private static void CreateMassGeometry(Document familyDoc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters)
    {
        using Transaction familyTrans = new(familyDoc, "Create Mass Geometry");
        _ = familyTrans.Start();

        ReferenceArray profile = BuildProfile(familyDoc, boundaryCurves);

        double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

        _ = familyDoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * heightInFeet);

        _ = familyTrans.Commit();
    }

    private static ReferenceArray BuildProfile(Document familyDoc, IList<Curve> boundaryCurves)
    {
        IList<Curve> sortedCurves = GeometryHelper.SortCurvesContiguous(boundaryCurves);

        Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
        SketchPlane sketchPlane = SketchPlane.Create(familyDoc, plane);

        ReferenceArray profile = new();

        foreach (Curve curve in sortedCurves)
        {
            ModelCurve modelCurve = familyDoc.FamilyCreate.NewModelCurve(curve, sketchPlane);
            profile.Append(modelCurve.GeometryCurve.Reference);
        }

        return profile;
    }

    private static FamilyInstance? PlaceMassInstance(Document doc, Family family, Level baseLevel)
    {
        using Transaction projectTrans = new(doc, "Place Site Mass");
        _ = projectTrans.Start();

        FamilyInstance? massInstance = null;
        FamilySymbol? symbol = GetFamilySymbol(doc, family);

        if (symbol is not null)
        {
            if (!symbol.IsActive)
            {
                symbol.Activate();
            }

            massInstance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, baseLevel, StructuralType.NonStructural);
        }

        _ = projectTrans.Commit();

        return massInstance;
    }

    private static FamilySymbol? GetFamilySymbol(Document doc, Family family)
    {
        ElementId? symbolId = family.GetFamilySymbolIds().FirstOrDefault();

        return symbolId is null ? null : doc.GetElement(symbolId) as FamilySymbol;
    }

    private static void EnableMassVisibility(Document doc, View view)
    {
        using Transaction visibilityTrans = new(doc, "Enable Mass Visibility");
        _ = visibilityTrans.Start();
        _ = EnableMassVisibilityOnView(view);
        _ = visibilityTrans.Commit();
    }

    private void CreateLevelsAndMassFloors(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        _logger.LogInformation("Creating levels and mass floors. First floor: {FirstFloor}mm, Typical floor: {TypicalFloor}mm, Floors count: {Count}",
            parameters.FirstFloorHeightMm, parameters.TypicalFloorHeightMm, parameters.TotalFloorsCount);
        
        using Transaction levelsTrans = new(doc, "Create Levels and Mass Floors");
        _ = levelsTrans.Start();

        List<Level> levels = GetAllLevels(doc);
        Level? zeroLevel = FindZeroLevel(levels);
        ElementId? massLevelId = massInstance.LevelId != ElementId.InvalidElementId ? massInstance.LevelId : null;
        Level? massLevel = massLevelId is not null ? doc.GetElement(massLevelId) as Level : null;

        if (parameters.DeleteExistingLevels)
        {
            DeleteUserLevelsExceptZero(doc, zeroLevel?.Id, massLevelId);
            levels = GetAllLevels(doc);
            zeroLevel = FindZeroLevel(levels);
            massLevel = massLevelId is not null ? doc.GetElement(massLevelId) as Level : null;
        }

        double baseElevation = zeroLevel?.Elevation ?? massLevel?.Elevation ?? 0.0;
        int startIndex = GetStartingLevelIndex(zeroLevel);

        List<Level> targetLevels = [];
        HashSet<ElementId> targetLevelIds = [];

        if (zeroLevel is not null)
        {
            AddLevelIfUnique(targetLevels, targetLevelIds, zeroLevel);
        }
        else if (massLevel is not null)
        {
            AddLevelIfUnique(targetLevels, targetLevelIds, massLevel);
        }

        IList<Level> createdLevels = CreateOrGetLevels(doc, parameters, baseElevation, startIndex, levels);

        foreach (Level level in createdLevels)
        {
            AddLevelIfUnique(targetLevels, targetLevelIds, level);
        }

        CreateMassFloors(doc, massInstance, targetLevels);

        _logger.LogInformation("Created {LevelCount} levels and mass floors", targetLevels.Count);
        
        _ = levelsTrans.Commit();
    }

    private static void AddLevelIfUnique(ICollection<Level> levels, ISet<ElementId> levelIds, Level level)
    {
        if (levelIds.Add(level.Id))
        {
            levels.Add(level);
        }
    }

    private static List<Level> GetAllLevels(Document doc)
    {
        return [.. new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()];
    }

    private static Level? FindZeroLevel(IEnumerable<Level> levels)
    {
        double tolerance = UnitManager.MmToFoot(5);

        return levels.FirstOrDefault(level => Math.Abs(level.Elevation) <= tolerance);
    }

    private void DeleteUserLevelsExceptZero(Document doc, ElementId? zeroLevelId, ElementId? massLevelId)
    {
        double tolerance = UnitManager.MmToFoot(1);
        List<ElementId> toDelete = [];

        foreach (Level level in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
        {
            if ((zeroLevelId is not null && level.Id == zeroLevelId) || (massLevelId is not null && level.Id == massLevelId))
            {
                continue;
            }

            if (Math.Abs(level.Elevation) <= tolerance)
            {
                continue;
            }

            toDelete.Add(level.Id);
        }

        if (toDelete.Count > 0)
        {
            _logger.LogInformation("Deleting {Count} existing levels", toDelete.Count);
            _ = doc.Delete(toDelete);
        }
    }

    private static IList<Level> CreateOrGetLevels(Document doc, SiteLayoutParameters parameters, double baseElevation, int startIndex, IList<Level> existingLevels)
    {
        List<Level> createdLevels = [];
        HashSet<string> usedNames = new(existingLevels.Select(level => level.Name), StringComparer.OrdinalIgnoreCase);

        double currentElevation = baseElevation + UnitManager.MmToFoot(parameters.FirstFloorHeightMm);
        int index = startIndex;

        AddLevelAtElevation(currentElevation, ref index);

        int typicalFloorsCount = Math.Max(0, parameters.TotalFloorsCount - 1);

        for (int i = 0; i < typicalFloorsCount; i++)
        {
            currentElevation += UnitManager.MmToFoot(parameters.TypicalFloorHeightMm);
            AddLevelAtElevation(currentElevation, ref index);
        }

        if (parameters.ParapetHeightMm > 0)
        {
            currentElevation += UnitManager.MmToFoot(parameters.ParapetHeightMm);
            AddLevelAtElevation(currentElevation, ref index);
        }

        return createdLevels;

        void AddLevelAtElevation(double elevation, ref int nextIndex)
        {
            Level? level = FindLevelByElevation(existingLevels, elevation);

            if (level is null)
            {
                level = Level.Create(doc, elevation);
                level.Name = GetUniqueLevelName(usedNames, nextIndex);
                existingLevels.Add(level);
            }

            createdLevels.Add(level);
            nextIndex++;
        }
    }

    private static Level? FindLevelByElevation(IEnumerable<Level> levels, double elevation)
    {
        double tolerance = UnitManager.MmToFoot(1);

        return levels.FirstOrDefault(level => Math.Abs(level.Elevation - elevation) <= tolerance);
    }

    private static int GetStartingLevelIndex(Level? zeroLevel)
    {
        if (zeroLevel is not null)
        {
            Match match = LevelNameRegex.Match(zeroLevel.Name);

            if (match.Success && int.TryParse(match.Groups[1].Value, out int index))
            {
                return index + 1;
            }
        }

        return 1;
    }

    private static string GetUniqueLevelName(ISet<string> usedNames, int startingIndex)
    {
        int index = startingIndex;
        string name;

        do
        {
            name = $"Уровень {index}";
            index++;
        }
        while (usedNames.Contains(name));

        _ = usedNames.Add(name);

        return name;
    }

    private static void CreateMassFloors(Document doc, FamilyInstance massInstance, IEnumerable<Level> levels)
    {
        ICollection<ElementId> existingLevelIds = MassInstanceUtils.GetMassLevelIds(doc, massInstance.Id);

        foreach (Level level in levels)
        {
            if (!existingLevelIds.Contains(level.Id))
            {
                _ = MassInstanceUtils.AddMassLevelDataToMassInstance(doc, massInstance.Id, level.Id);
            }
        }
    }

    private static bool EnableMassVisibilityOnView(View view)
    {
        if (view is not View3D and not ViewPlan)
        {
            Debug.WriteLine($"View type {view.GetType().Name} does not support mass visibility.");
            return false;
        }

        Document doc = view.Document;
        bool modified = false;

        if (doc.MassDisplayTemporaryOverride != MassDisplayTemporaryOverrideType.ShowMassByViewSettings)
        {
            doc.MassDisplayTemporaryOverride = MassDisplayTemporaryOverrideType.ShowMassByViewSettings;
            modified = true;
        }

        Parameter showMassParam = view.get_Parameter(BuiltInParameter.VIEW_SHOW_MASSING);

        if (showMassParam is { IsReadOnly: false, HasValue: true })
        {
            int currentValue = showMassParam.AsInteger();

            if (currentValue != 1)
            {
                modified = showMassParam.Set(1);
            }
        }

        modified |= RevitViewHelper.SetCategoryVisibleSafe(view, BuiltInCategory.OST_Mass);
        modified |= RevitViewHelper.SetCategoryVisibleSafe(view, BuiltInCategory.OST_MassFloor);

        return modified;
    }
}
