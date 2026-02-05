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

    /// <summary>
    /// Обновляет высоту массы путем редактирования семейства
    /// </summary>
    public static void UpdateMassHeight(Document doc, FamilyInstance massInstance, double newHeightInFeet)
    {
        Family? family = massInstance.Symbol?.Family;

        if (family == null)
        {
            return;
        }

        Document familyDoc = doc.EditFamily(family);

        if (familyDoc == null)
        {
            return;
        }

        try
        {
            TransactionHelper.CreateTransaction(familyDoc, "Update Mass Height", () =>
            {
                GenericForm? extrusion = new FilteredElementCollector(familyDoc)
                    .OfClass(typeof(GenericForm))
                    .Cast<GenericForm>()
                    .FirstOrDefault();

                if (extrusion != null)
                {
                    IList<Curve> profileCurves = ExtractProfileCurves(familyDoc, extrusion);

                    familyDoc.Delete(extrusion.Id);

                    if (profileCurves.Count > 0)
                    {
                        ReferenceArray newProfile = BuildProfile(familyDoc, profileCurves);
                        familyDoc.FamilyCreate.NewExtrusionForm(true, newProfile, XYZ.BasisZ * newHeightInFeet);
                    }
                }

                FamilyManager familyManager = familyDoc.FamilyManager;
                FamilyParameter? heightParam = familyManager.get_Parameter(HeightParameterName);
                if (heightParam != null)
                {
                    familyManager.Set(heightParam, newHeightInFeet);
                }
            });

            familyDoc.LoadFamily(doc, new FamilyLoadOptions());
        }
        finally
        {
            familyDoc.Close(false);
        }
    }

    private static IList<Curve> ExtractProfileCurves(Document familyDoc, GenericForm extrusion)
    {
        List<Curve> curves = [];

        Options options = new() { ComputeReferences = false, DetailLevel = ViewDetailLevel.Fine };
        GeometryElement? geometry = extrusion.get_Geometry(options);

        if (geometry != null)
        {
            foreach (GeometryObject geomObj in geometry)
            {
                if (geomObj is Solid solid)
                {
                    Face? bottomFace = GetBottomFace(solid);
                    if (bottomFace != null)
                    {
                        foreach (EdgeArray edgeLoop in bottomFace.EdgeLoops)
                        {
                            foreach (Edge edge in edgeLoop)
                            {
                                curves.Add(edge.AsCurve());
                            }
                        }
                        break;
                    }
                }
            }
        }

        return curves;
    }

    private static Face? GetBottomFace(Solid solid)
    {
        Face? bottomFace = null;
        double minZ = double.MaxValue;

        foreach (Face face in solid.Faces)
        {
            if (face is PlanarFace planarFace)
            {
                XYZ normal = planarFace.FaceNormal;

                if (Math.Abs(normal.Z + 1) < 0.001)
                {
                    BoundingBoxUV bbox = planarFace.GetBoundingBox();
                    UV mid = (bbox.Min + bbox.Max) / 2;
                    XYZ point = planarFace.Evaluate(mid);

                    if (point.Z < minZ)
                    {
                        minZ = point.Z;
                        bottomFace = face;
                    }
                }
            }
        }

        return bottomFace;
    }

    private static string GetMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app)
    {
        const string massTemplateKeyword = "��������������� �������";
        string templateFolder = app.FamilyTemplatePath;

        if (Directory.Exists(templateFolder))
        {
            DirectoryInfo templateDirectory = new(templateFolder);
            DirectoryInfo? rootDirectory = templateDirectory.Parent;

            if (rootDirectory == null)
            {
                return string.Empty;
            }

            string[] familyFiles = Directory.GetFiles(rootDirectory.FullName, "*.rft", SearchOption.AllDirectories);
            string templatePath = familyFiles.FirstOrDefault(f => f.IndexOf(massTemplateKeyword, StringComparison.OrdinalIgnoreCase) >= 0) ?? string.Empty;

            return string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath)
                ? throw new Exception("������ ���������������� �������� �� ������.")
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
