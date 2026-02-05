using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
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

    public static FamilyInstance? CreateMass(Document doc, IList<Curve> boundaryCurves, double heightInFeet, Level baseLevel)
    {
        Document familyDoc = CreateMassFamilyDocument(doc);

        try
        {
            CreateMassGeometry(familyDoc, boundaryCurves, heightInFeet);

            Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());

            return PlaceMassInstance(doc, family, baseLevel);
        }
        finally
        {
            _ = familyDoc.Close(false);
        }
    }

    static Document CreateMassFamilyDocument(Document doc)
    {
        const string MassTemplateKeyword = "формообразующий элемент";

        string templatePath = GetMassTemplatePathOrThrow(doc.Application, MassTemplateKeyword);

        return doc.Application.NewFamilyDocument(templatePath);
    }



    private static string GetMassTemplatePathOrThrow(Autodesk.Revit.ApplicationServices.Application app, string massTemplateKeyword)
    {
        string templatePath = FindMassTemplatePath(app, massTemplateKeyword);

        if (string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath))
        {
            throw new Exception("Шаблон формообразующего элемента не найден.");
        }

        return templatePath;
    }

    private static string FindMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app, string massTemplateKeyword)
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

        return familyFiles.FirstOrDefault(f => f.IndexOf(massTemplateKeyword, StringComparison.OrdinalIgnoreCase) >= 0) ?? string.Empty;
    }

    public static void CreateMassGeometry(Document familyDoc, IList<Curve> boundaryCurves, double heightInFeet)
    {
        TransactionHelper.CreateTransaction(familyDoc, "Create Mass Geometry", () =>
        {
            ReferenceArray profile = BuildProfile(familyDoc, boundaryCurves);

            familyDoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * heightInFeet);
        });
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

    public static FamilyInstance? PlaceMassInstance(Document doc, Family family, Level baseLevel)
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
        ElementId? symbolId = family.GetFamilySymbolIds().FirstOrDefault();

        return symbolId is null ? null : doc.GetElement(symbolId) as FamilySymbol;
    }
}
