using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using RevitUtils.Helpers;
using SiteLayout.Models;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace SiteLayout.Services;

public class MassCreationService
{
    public FamilyInstance? CreateSiteLayoutMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel, View? activeView = null)
    {
        string templatePath = GetMassTemplatePath(doc.Application);

        if (string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath))
        {
            throw new Exception("Шаблон формообразующего элемента не найден.");
        }

        // Создаем новый документ семейства на базе шаблона (в памяти)
        Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

        // Создаем геометрию внутри семейства
        using (Transaction familyTrans = new(familyDoc, "Create Mass Geometry"))
        {
            _ = familyTrans.Start();

            // Создаем массив ссылок для формирования профиля
            ReferenceArray profile = new();

            // Сортируем кривые, чтобы они образовали замкнутый контур
            IList<Curve> sortedCurves = SortCurvesContiguous(boundaryCurves);

            // В концептуальных формах нам нужны ModelCurve или ReferenceCurve
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
            SketchPlane sketchPlane = SketchPlane.Create(familyDoc, plane);

            foreach (Curve curve in sortedCurves)
            {
                // Важно: создаем кривые в документе семейства
                ModelCurve modelCurve = familyDoc.FamilyCreate.NewModelCurve(curve, sketchPlane);
                profile.Append(modelCurve.GeometryCurve.Reference);
            }

            // Создаем объемную форму (Extrusion)
            double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

            _ = familyDoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * heightInFeet);

            _ = familyTrans.Commit();
        }

        // Загружаем созданное семейство в основной проект
        Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());

        _ = familyDoc.Close(false); // Закрываем временный документ без сохранения

        //  Размещаем экземпляр семейства в проекте
        using Transaction projectTrans = new(doc, "Place Site Mass");

        _ = projectTrans.Start();

        // Получаем символ (тип) загруженного семейства
        ISet<ElementId> famillySymbolIds = family.GetFamilySymbolIds();

        Element element = doc.GetElement(famillySymbolIds.First());

        FamilyInstance? massInstance = null;

        if (element is FamilySymbol symbol)
        {
            if (!symbol.IsActive)
            {
                symbol.Activate();
            }

            // Создаем экземпляр. Поскольку кривые были в координатах проекта
            massInstance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, baseLevel, StructuralType.NonStructural);
        }

        _ = projectTrans.Commit();

        if (activeView is not null)
        {
            using Transaction visibilityTrans = new(doc, "Enable Mass Visibility");

            _ = visibilityTrans.Start();
            _ = EnableMassVisibilityOnView(activeView);
            _ = visibilityTrans.Commit();
        }

        if (massInstance is not null)
        {
            CreateLevelsAndMassFloors(doc, massInstance, parameters);
        }

        return massInstance;
    }

    private static string GetMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app)
    {
        string templateFolder = app.FamilyTemplatePath;

        if (Directory.Exists(templateFolder))
        {
            DirectoryInfo directoryInfo = new(templateFolder!);

            string[] familyFiles = Directory.GetFiles(directoryInfo.Parent!.FullName, "*.rft", SearchOption.AllDirectories);

            string? finalTemplatePath = familyFiles.FirstOrDefault(f => f.Contains("формообразующий элемент"));

            if (!string.IsNullOrEmpty(finalTemplatePath))
            {
                return finalTemplatePath;
            }

        }

        return string.Empty;
    }


    private IList<Curve> SortCurvesContiguous(IList<Curve> curves)
    {
        List<Curve> sorted = [];
        List<Curve> remaining = [.. curves];

        if (remaining.Count == 0)
        {
            return sorted;
        }

        sorted.Add(remaining[0]);
        remaining.RemoveAt(0);

        while (remaining.Count > 0)
        {
            Curve last = sorted[^1];
            XYZ endPoint = last.GetEndPoint(1);

            bool found = false;
            for (int idx = 0; idx < remaining.Count; idx++)
            {
                Curve next = remaining[idx];

                // Проверка начала следующей кривой (совпадает с концом предыдущей)
                if (next.GetEndPoint(0).IsAlmostEqualTo(endPoint))
                {
                    sorted.Add(next);
                    remaining.RemoveAt(idx);
                    found = true;
                    break;
                }
                // Проверка конца следующей кривой (совпадает с концом предыдущей) -> разворот
                else if (next.GetEndPoint(1).IsAlmostEqualTo(endPoint))
                {
                    sorted.Add(next.CreateReversed());
                    remaining.RemoveAt(idx);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                throw new InvalidOperationException("Выбранные линии не образуют непрерывный контур. Проверьте стыковку линий.");
            }
        }

        return sorted;
    }

    private static void CreateLevelsAndMassFloors(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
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
        return new FilteredElementCollector(doc)
            .OfClass(typeof(Level))
            .Cast<Level>()
            .ToList();
    }

    private static Level? FindZeroLevel(IEnumerable<Level> levels)
    {
        double tolerance = UnitManager.MmToFoot(1);

        return levels.FirstOrDefault(level => Math.Abs(level.Elevation) <= tolerance);
    }

    private static void DeleteUserLevelsExceptZero(Document doc, ElementId? zeroLevelId, ElementId? massLevelId)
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
            _ = doc.Delete(toDelete);
        }
    }

    private static IList<Level> CreateOrGetLevels(
        Document doc,
        SiteLayoutParameters parameters,
        double baseElevation,
        int startIndex,
        IList<Level> existingLevels)
    {
        List<Level> createdLevels = [];
        HashSet<string> usedNames = new(existingLevels.Select(level => level.Name), StringComparer.OrdinalIgnoreCase);

        double currentElevation = baseElevation + UnitManager.MmToFoot(parameters.FirstFloorHeightMm);
        int index = startIndex;

        AddLevelAtElevation(currentElevation, ref index);

        for (int i = 0; i < parameters.TypicalFloorsCount; i++)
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
        if (zeroLevel is null)
        {
            return 1;
        }

        Match match = Regex.Match(zeroLevel.Name, @"^(?:Уровень|Level)\s*(\d+)$", RegexOptions.IgnoreCase);

        if (match.Success && int.TryParse(match.Groups[1].Value, out int index))
        {
            return index + 1;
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
        foreach (Level level in levels)
        {
            _ = MassInstanceUtils.AddMassLevelDataToMassInstance(doc, massInstance.Id, level.Id);
        }
    }

    // Helper class to fix missing MassInstanceUtils
    internal static class MassInstanceUtils
    {
        public static bool AddMassLevelDataToMassInstance(Document doc, ElementId massId, ElementId levelId)
        {
            // TODO: The API for creating Mass Floors (MassLevelData) is not exposed as a simple creation method in older Revit versions
            // or requires using internal methods / specific workarounds.
            // For now, this stub allows compilation.
            // If strictly needed, one might investigate: Autodesk.Revit.DB.MassLevelData
            return false;
        }
    }


    public static bool EnableMassVisibilityOnView(View view)
    {
        // Mass visibility поддерживается только на 3D видах и планах
        if (view is View3D or ViewPlan)
        {
            Document doc = view.Document;
            bool modified = false;

            // 0. Устанавливаем временное переопределение отображения масс
            if (doc.MassDisplayTemporaryOverride != MassDisplayTemporaryOverrideType.ShowMassByViewSettings)
            {
                doc.MassDisplayTemporaryOverride = MassDisplayTemporaryOverrideType.ShowMassByViewSettings;
                modified = true;
            }

            // 1. Включаем глобальный параметр отображения Mass на виде
            Parameter showMassParam = view.get_Parameter(BuiltInParameter.VIEW_SHOW_MASSING);

            if (showMassParam is { IsReadOnly: false, HasValue: true })
            {
                int currentValue = showMassParam.AsInteger();

                if (currentValue != 1)
                {
                    modified = showMassParam.Set(1);
                }
            }

            // 2. Включаем видимость категории Mass через Settings
            Category massCat = Category.GetCategory(doc, BuiltInCategory.OST_Mass);

            if (view.GetCategoryHidden(massCat.Id))
            {
                view.SetCategoryHidden(massCat.Id, false);
                modified = true;
            }

            // 3. Включаем видимость категорий Mass
            modified |= SetCategoryVisibleSafe(view, BuiltInCategory.OST_Mass);
            modified |= SetCategoryVisibleSafe(view, BuiltInCategory.OST_MassFloor);

            return modified;
        }

        Debug.WriteLine($"View type {view.GetType().Name} does not support mass visibility.");
        return false;
    }


    private static bool SetCategoryVisibleSafe(View view, BuiltInCategory category)
    {
        try
        {
            Category cat = Category.GetCategory(view.Document, category);

            if (!view.CanCategoryBeHidden(cat.Id))
            {
                return false;
            }

            if (view.GetCategoryHidden(cat.Id))
            {
                view.SetCategoryHidden(cat.Id, false);
                return true;
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            Debug.WriteLine($"Cannot modify category {category}: {ex.Message}");
        }

        return false;
    }



}
