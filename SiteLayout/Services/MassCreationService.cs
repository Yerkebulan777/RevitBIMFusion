using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;
using System.IO;
using GroupTypeId = Autodesk.Revit.DB.GroupTypeId;

namespace SiteLayout.Services;

public class MassCreationService(ILogger<MassCreationService> logger)
{
    private const string MassTemplateKeyword = "формообразующий элемент";
    private readonly ILogger<MassCreationService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public FamilyInstance? CreateMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel, View? activeView = null)
    {
        _logger.LogInformation("Starting site layout mass creation with {CurveCount} boundary curves", boundaryCurves.Count);

        string templatePath = GetMassTemplatePathOrThrow(doc.Application);

        Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

        try
        {
            CreateMassGeometry(familyDoc, boundaryCurves, parameters);
            CreateFamilyTypeParameters(familyDoc);

            Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());

            // Вычисляем площадь контура для установки в параметр типа
            double floorAreaSqFt = GeometryHelper.CalculatePolygonArea(boundaryCurves);
            double floorAreaSqM = UnitManager.FootSqToMeterSq(floorAreaSqFt);

            FamilyInstance? massInstance = PlaceMassInstance(doc, family, baseLevel, floorAreaSqM);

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
        if (doc is null)
        {
            throw new ArgumentNullException(nameof(doc));
        }
        if (parameters is null)
        {
            throw new ArgumentNullException(nameof(parameters));
        }
        if (massInstance is null)
        {
            throw new ArgumentNullException(nameof(massInstance));
        }

        _logger.LogInformation("Applying site layout to existing mass {MassId}", massInstance.Id);

        CreateLevelsAndMassFloors(doc, massInstance, parameters);
    }

    private string GetMassTemplatePathOrThrow(Autodesk.Revit.ApplicationServices.Application app)
    {
        string templatePath = FindMassTemplatePath(app);

        if (string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath))
        {
            _logger.LogError("Mass template not found: {TemplatePath}", app.FamilyTemplatePath);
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
        TransactionHelper.CreateTransaction(familyDoc, "Create Mass Geometry", () =>
        {
            ReferenceArray profile = BuildProfile(familyDoc, boundaryCurves);

            double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

            _ = familyDoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * heightInFeet);
        });
    }

    private static void CreateFamilyTypeParameters(Document familyDoc)
    {
        TransactionHelper.CreateTransaction(familyDoc, "Create Type Parameters", () =>
        {
            FamilyManager familyManager = familyDoc.FamilyManager;

            // Параметры площадей
            CreateTypeParameter(familyManager, ParameterConstants.TypicalFloorSaleableAreaParameterName, SpecTypeId.Area);
            CreateTypeParameter(familyManager, ParameterConstants.BuiltInCommercialAreaParameterName, SpecTypeId.Area);
            CreateTypeParameter(familyManager, ParameterConstants.AttachedCommercialAreaParameterName, SpecTypeId.Area);

            // Маркер создания из линий (Yes/No)
            CreateTypeParameter(familyManager, ParameterConstants.CreatedFromLinesMarkerParameterName, SpecTypeId.Boolean.YesNo);

            // Установить маркер в true (1 = Yes)
            FamilyParameter? markerParam = familyManager.get_Parameter(ParameterConstants.CreatedFromLinesMarkerParameterName);
            if (markerParam != null)
            {
                familyManager.Set(markerParam, 1);
            }
        });
    }

    private static void CreateTypeParameter(FamilyManager familyManager, string paramName, ForgeTypeId specTypeId)
    {
        FamilyParameter? existing = familyManager.get_Parameter(paramName);
        if (existing == null)
        {
            _ = familyManager.AddParameter(paramName, GroupTypeId.Data, specTypeId, isInstance: false);
        }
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

    private static FamilyInstance? PlaceMassInstance(Document doc, Family family, Level baseLevel, double floorAreaSqM)
    {
        FamilyInstance? massInstance = null;

        TransactionHelper.CreateTransaction(doc, "Place Site Mass", () =>
        {
            FamilySymbol? symbol = GetFamilySymbol(doc, family);

            if (symbol is not null)
            {
                if (!symbol.IsActive)
                {
                    symbol.Activate();
                }

                double totalAreaSqFt = UnitManager.MeterSqToFootSq(floorAreaSqM);
                SetFamilyTypeAreaParameter(symbol, "Общая площадь здания", totalAreaSqFt);

                massInstance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, baseLevel, StructuralType.NonStructural);
            }
        });

        return massInstance;
    }

    private static void SetFamilyTypeAreaParameter(FamilySymbol symbol, string paramName, double areaValueSqFt)
    {
        Parameter? param = symbol.LookupParameter(paramName);

        if (param is not null && !param.IsReadOnly)
        {
            _ = param.Set(areaValueSqFt);
        }
    }

    private static FamilySymbol? GetFamilySymbol(Document doc, Family family)
    {
        ElementId? symbolId = family.GetFamilySymbolIds().FirstOrDefault();

        return symbolId is null ? null : doc.GetElement(symbolId) as FamilySymbol;
    }

    private void CreateLevelsAndMassFloors(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        _logger.LogInformation("Creating levels and mass floors. First floor: {FirstFloor}mm, Typical floor: {TypicalFloor}mm, Floors count: {Count}",
            parameters.FirstFloorHeightMm, parameters.TypicalFloorHeightMm, parameters.TotalFloorsCount);

        TransactionHelper.CreateTransaction(doc, "Create Levels and Mass Floors", () =>
        {
            List<Level> levels = LevelHelper.GetSortedLevels(doc);
            Level? zeroLevel = LevelHelper.FindZeroLevel(levels);
            ElementId? massLevelId = massInstance.LevelId != ElementId.InvalidElementId ? massInstance.LevelId : null;
            Level? massLevel = massLevelId is not null ? doc.GetElement(massLevelId) as Level : null;

            ICollection<ElementId> oldMassLevelIds = MassInstanceUtils.GetMassLevelIds(doc, massInstance.Id);

            double baseElevation = zeroLevel?.Elevation ?? massLevel?.Elevation ?? 0.0;

            if (zeroLevel is not null)
            {
                HashSet<string> usedNames = new(levels.Select(level => level.Name), StringComparer.OrdinalIgnoreCase);
                string? existingName = zeroLevel.Name;

                if (!string.IsNullOrWhiteSpace(existingName))
                {
                    _ = usedNames.Remove(existingName!);
                }

                string newName = LevelHelper.GetUniqueLevelName(usedNames, 1);

                if (!string.Equals(zeroLevel.Name, newName, StringComparison.OrdinalIgnoreCase))
                {
                    zeroLevel.Name = newName;
                }
            }

            int startIndex = LevelHelper.GetStartingLevelIndex(zeroLevel);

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

            DeleteStaleLevels(doc, oldMassLevelIds, targetLevelIds);

            _logger.LogInformation("Created {LevelCount} levels and mass floors", targetLevels.Count);
        });
    }

    private static void AddLevelIfUnique(ICollection<Level> levels, ISet<ElementId> levelIds, Level level)
    {
        if (levelIds.Add(level.Id))
        {
            levels.Add(level);
        }
    }

    private void DeleteStaleLevels(Document doc, ICollection<ElementId> oldMassLevelIds, ISet<ElementId> targetLevelIds)
    {
        List<ElementId> toDelete = oldMassLevelIds
            .Where(id => !targetLevelIds.Contains(id))
            .ToList();

        foreach (ElementId levelId in toDelete)
        {
            try
            {
                _ = doc.Delete(levelId);
                _logger.LogInformation("Deleted stale level {LevelId}", levelId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not delete stale level {LevelId}: {Message}", levelId, ex.Message);
            }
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
            Level? level = LevelHelper.FindLevelByElevation(existingLevels, elevation);
            string? existingName = level?.Name;

            if (level is null)
            {
                level = Level.Create(doc, elevation);
                level.Name = LevelHelper.GetUniqueLevelName(usedNames, nextIndex);
                existingLevels.Add(level);
            }
            else if (!string.IsNullOrWhiteSpace(existingName))
            {
                _ = usedNames.Remove(existingName!);
                level.Name = LevelHelper.GetUniqueLevelName(usedNames, nextIndex);
            }

            createdLevels.Add(level);
            nextIndex++;
        }
    }


    private static void CreateMassFloors(Document doc, FamilyInstance massInstance, IEnumerable<Level> levels)
    {
        ICollection<ElementId> existingLevelIds = MassInstanceUtils.GetMassLevelIds(doc, massInstance.Id);
        HashSet<ElementId> targetLevelIds = new(levels.Select(l => l.Id));

        foreach (ElementId existingId in existingLevelIds)
        {
            if (!targetLevelIds.Contains(existingId))
            {
                MassInstanceUtils.RemoveMassLevelDataFromMassInstance(doc, massInstance.Id, existingId);
            }
        }

        foreach (Level level in levels)
        {
            if (!existingLevelIds.Contains(level.Id))
            {
                _ = MassInstanceUtils.AddMassLevelDataToMassInstance(doc, massInstance.Id, level.Id);
            }
        }
    }

}
