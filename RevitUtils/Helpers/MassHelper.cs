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
        string templatePath = GetMassTemplatePath(doc.Application);

        Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

        try
        {
            TransactionHelper.CreateTransaction(familyDoc, "Create Mass Geometry", () =>
            {
                ReferenceArray profile = BuildProfile(familyDoc, boundaryCurves);

                familyDoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * heightInFeet);

                CreateHeightParameter(familyDoc, heightInFeet);
            });

            Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());

            return PlaceMassInstance(doc, family, baseLevel);
        }
        finally
        {
            familyDoc.Close(false);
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
