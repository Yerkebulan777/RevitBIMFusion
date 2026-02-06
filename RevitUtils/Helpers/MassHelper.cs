using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using System.Diagnostics;
using System.IO;

namespace RevitUtils.Helpers;

public static class MassHelper
{
    public static void CreateMassFloorOnBaseLevel(Document doc, FamilyInstance massInstance, Level baseLevel)
    {
        TransactionHelper.CreateTransaction(doc, "Create Mass Floor on Base Level", () =>
        {
            ICollection<ElementId> existingLevelIds = MassInstanceUtils.GetMassLevelIds(doc, massInstance.Id);

            foreach (ElementId existingId in existingLevelIds)
            {
                if (existingId != baseLevel.Id)
                {
                    MassInstanceUtils.RemoveMassLevelDataFromMassInstance(doc, massInstance.Id, existingId);
                }
            }

            if (!existingLevelIds.Contains(baseLevel.Id))
            {
                _ = MassInstanceUtils.AddMassLevelDataToMassInstance(doc, massInstance.Id, baseLevel.Id);
            }
        });
    }

    public const string HeightParameterName = "Высота здания";

    public static FamilyInstance? CreateMassGeometry(Document doc, IList<Curve> boundaryCurves, double heightInFeet, Level baseLevel)
    {
        if (boundaryCurves is null || boundaryCurves.Count < 3)
        {
            throw new ArgumentException($"At least 3 boundary curves required. Got: {boundaryCurves?.Count ?? 0}", nameof(boundaryCurves));
        }

        if (heightInFeet <= 0)
        {
            throw new ArgumentException($"Height must be positive. Got: {heightInFeet}", nameof(heightInFeet));
        }

        string templatePath = GetMassTemplatePath(doc.Application);

        if (string.IsNullOrEmpty(templatePath))
        {
            throw new InvalidOperationException("Mass template path is empty. Cannot create mass family.");
        }

        Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

        try
        {
            TransactionHelper.CreateTransaction(familyDoc, "Create Mass Geometry", () =>
            {
                try
                {
                    ReferenceArray profile = BuildProfile(familyDoc, boundaryCurves);

                    if (profile is null || profile.Size == 0)
                    {
                        throw new InvalidOperationException($"Failed to build profile from {boundaryCurves.Count} curves. Profile is empty.");
                    }

                    // Критическое место: создание extrusion формы
                    // Ошибка "Cannot create extrude form" возникает здесь
                    Form extrusionForm = familyDoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * heightInFeet);

                    if (extrusionForm is null)
                    {
                        throw new InvalidOperationException("NewExtrusionForm returned null.");
                    }

                    CreateHeightParameter(familyDoc, heightInFeet);
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
                {
                    throw new InvalidOperationException(
                        $"Failed to create extrusion form. Curves may not form a valid closed loop. " +
                        $"Curve count: {boundaryCurves.Count}, Height: {heightInFeet:F3} ft. " +
                        $"Original error: {ex.Message}", ex);
                }
            });

            Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());

            if (family is null)
            {
                throw new InvalidOperationException("Failed to load family into project document.");
            }

            return PlaceMassInstance(doc, family, baseLevel);
        }
        catch
        {
            familyDoc.Close(false);
            throw;
        }
    }

    private static void CreateHeightParameter(Document familyDoc, double initialHeight)
    {
        FamilyManager familyManager = familyDoc.FamilyManager;

        FamilyParameter? heightParam = familyManager.get_Parameter(HeightParameterName);

        if (heightParam == null)
        {
            heightParam = familyManager.AddParameter(
                HeightParameterName,
                GroupTypeId.Constraints,
                SpecTypeId.Length,
                isInstance: true);
        }

        familyManager.Set(heightParam, initialHeight);
    }

    private static string GetMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app)
    {
        const string massTemplateKeyword = "формообразующий элемент";
        string templateFolder = app.FamilyTemplatePath;

        if (Directory.Exists(templateFolder))
        {
            DirectoryInfo templateDirectory = new(templateFolder);
            DirectoryInfo? rootDirectory = templateDirectory.Parent;
            Debug.WriteLine(rootDirectory);

            if (rootDirectory == null)
            {
                return string.Empty;
            }

            string[] familyFiles = Directory.GetFiles(rootDirectory.FullName, "*.rft", SearchOption.AllDirectories);
            string templatePath = familyFiles.FirstOrDefault(f => f.IndexOf(massTemplateKeyword, StringComparison.OrdinalIgnoreCase) >= 0) ?? string.Empty;

            return string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath)
                ? throw new Exception("Не удалось найти шаблон формы!")
                : templatePath;
        }

        return string.Empty;
    }

    private static ReferenceArray BuildProfile(Document familyDoc, IList<Curve> boundaryCurves)
    {
        if (boundaryCurves is null || boundaryCurves.Count == 0)
        {
            throw new ArgumentException("Boundary curves cannot be null or empty", nameof(boundaryCurves));
        }

        // Сортируем кривые для создания замкнутого контура
        IList<Curve> sortedCurves;
        try
        {
            sortedCurves = GeometryHelper.SortCurvesContiguous(boundaryCurves);

            if (sortedCurves is null || sortedCurves.Count == 0)
            {
                throw new InvalidOperationException($"SortCurvesContiguous returned empty or null list. Input curves: {boundaryCurves.Count}");
            }

            if (sortedCurves.Count != boundaryCurves.Count)
            {
                throw new InvalidOperationException($"SortCurvesContiguous returned different number of curves. Input: {boundaryCurves.Count}, Output: {sortedCurves.Count}");
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to sort curves into contiguous chain. This usually means curves don't form a closed loop. Curves count: {boundaryCurves.Count}", ex);
        }

        Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
        SketchPlane sketchPlane = SketchPlane.Create(familyDoc, plane);

        if (sketchPlane is null)
        {
            throw new InvalidOperationException("Failed to create sketch plane.");
        }

        ReferenceArray profile = new();

        for (int i = 0; i < sortedCurves.Count; i++)
        {
            Curve curve = sortedCurves[i];

            if (curve is null)
            {
                throw new InvalidOperationException($"Curve at index {i} is null after sorting.");
            }

            try
            {
                ModelCurve modelCurve = familyDoc.FamilyCreate.NewModelCurve(curve, sketchPlane);

                if (modelCurve is null || modelCurve.GeometryCurve is null || modelCurve.GeometryCurve.Reference is null)
                {
                    throw new InvalidOperationException($"Failed to create model curve or get its reference for curve {i}.");
                }

                profile.Append(modelCurve.GeometryCurve.Reference);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to create model curve for curve {i} (Type: {curve.GetType().Name}, Length: {curve.Length:F3}). Error: {ex.Message}", ex);
            }
        }

        if (profile.Size != sortedCurves.Count)
        {
            throw new InvalidOperationException($"Profile reference count ({profile.Size}) doesn't match sorted curves count ({sortedCurves.Count}).");
        }

        return profile;
    }

    private static FamilyInstance? PlaceMassInstance(Document doc, Family family, Level baseLevel)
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

                massInstance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, baseLevel, StructuralType.NonStructural);
            }
        });

        return massInstance;
    }

    private static FamilySymbol? GetFamilySymbol(Document doc, Family family)
    {
        ElementId? symbolId = family.GetFamilySymbolIds()?.FirstOrDefault();

        return symbolId is null ? null : doc.GetElement(symbolId) as FamilySymbol;
    }



}
