using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Microsoft.Extensions.Logging;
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

    /// <summary>
    /// Создаёт геометрию формы (Mass) из кривых границ.
    /// </summary>
    /// <param name="doc">Project document</param>
    /// <param name="boundaryCurves">Кривые границ контура</param>
    /// <param name="heightInFeet">Высота формы в футах</param>
    /// <param name="baseLevel">Базовый уровень</param>
    /// <param name="configureParameters">Опциональный callback для добавления кастомных параметров в FamilyManager внутри транзакции</param>
    public static FamilyInstance? CreateMassGeometry(Document doc, IList<Curve> boundaryCurves, double heightInFeet, Level baseLevel, Action<Document>? configureParameters = null, ILogger? logger = null)
    {
        if (boundaryCurves is null || boundaryCurves.Count < 3)
        {
            throw new ArgumentException($"At least 3 boundary curves required. Got: {boundaryCurves?.Count ?? 0}", nameof(boundaryCurves));
        }

        string templatePath = GetMassTemplatePath(doc.Application, logger);

        if (string.IsNullOrEmpty(templatePath))
        {
            throw new InvalidOperationException("Mass template path is empty. Cannot create mass family.");
        }

        Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

        if (!familyDoc.IsFamilyDocument)
        {
            throw new InvalidOperationException($"The created document from template '{templatePath}' is not a family document.");
        }

        try
        {
            ReferenceArray? profile = null;

            TransactionHelper.CreateTransaction(familyDoc, "Create Mass Geometry", () =>
            {
                profile = BuildProfile(familyDoc, boundaryCurves);

                if (profile is null || profile.Size < 3)
                {
                    throw new InvalidOperationException($"Failed to build profile from {boundaryCurves.Count} curves.");
                }

                Form extrusionForm = familyDoc.FamilyCreate.NewExtrusionForm(true, profile, XYZ.BasisZ * heightInFeet);

                if (extrusionForm is null)
                {
                    throw new InvalidOperationException("NewExtrusionForm returned null.");
                }

                FamilyManager fm = familyDoc.FamilyManager;

                // Вызываем callback для добавления кастомных параметров
                configureParameters?.Invoke(familyDoc);
            });

            Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());

            if (family is null)
            {
                throw new InvalidOperationException("Failed to load family into project document.");
            }

            return PlaceMassInstance(doc, family, baseLevel);
        }
        finally
        {
            familyDoc.Close(false);
        }

    }

    private static string GetMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app, ILogger? logger = null)
    {
        const string massTemplateKeyword = "формообразующий элемент";
        string templateFolder = app.FamilyTemplatePath;

        if (Directory.Exists(templateFolder))
        {
            DirectoryInfo templateDirectory = new(templateFolder);
            DirectoryInfo? rootDirectory = templateDirectory.Parent;
            logger?.LogDebug("Mass template root directory: {Path}", rootDirectory?.FullName);

            if (rootDirectory == null)
            {
                return string.Empty;
            }

            string[] familyFiles = Directory.GetFiles(rootDirectory.FullName, "*.rft", SearchOption.AllDirectories);
            string templatePath = familyFiles.FirstOrDefault(f => f.Contains(massTemplateKeyword)) ?? string.Empty;

            if (string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath))
            {
                throw new Exception("Не удалось найти шаблон формы!");
            }
            else
            {
                return templatePath;
            }
        }

        return string.Empty;
    }

    private static ReferenceArray BuildProfile(Document familyDoc, IList<Curve> boundaryCurves)
    {
        if (boundaryCurves is null || boundaryCurves.Count == 0)
        {
            throw new ArgumentException("Boundary curves cannot be null or empty", nameof(boundaryCurves));
        }

        double planeElevation = GetAverageElevation(boundaryCurves);
        Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, planeElevation));
        IList<Curve> projectedCurves = ProjectCurvesToPlane(boundaryCurves, plane);

        // Сортируем кривые для создания замкнутого контура
        // GeometeryHelper.SortCurvesContiguous throw exception in case of error
        IList<Curve> sortedCurves = GeometryHelper.SortCurvesContiguous(projectedCurves);

        // --- NEW VALIDATION START ---
        // 1. Проверка на самопересечения
        var intersection = GeometryHelper.GetSelfIntersection(sortedCurves);
        if (intersection != null)
        {
            throw new InvalidOperationException($"Контур имеет самопересечение между линиями {intersection.Value.Index1} и {intersection.Value.Index2}.");
        }

        // 2 & 3. Валидация и Сортировка по часовой стрелке
        // EnsureClockwise внутри вызывает CurveLoop.Create, что служит строгой проверкой Revit на замкнутость (planar closed loop)
        try
        {
            // Для горизонтальной плоскости нормаль Z = (0,0,1)
            sortedCurves = GeometryHelper.EnsureClockwise(sortedCurves, XYZ.BasisZ);
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException argEx)
        {
             // Частая ошибка: The curves do not form a closed loop.
             throw new InvalidOperationException($"Revit не может создать замкнутый контур из данных линий. Возможно есть микро-разрывы или наложения. {argEx.Message}", argEx);
        }
        // --- NEW VALIDATION END ---

        SketchPlane sketchPlane = SketchPlane.Create(familyDoc, plane);

        if (sketchPlane is null)
        {
            throw new InvalidOperationException("Failed to create sketch plane.");
        }

        ReferenceArray profile = new();

        int currentIndex = -1;
        Curve? currentCurve = null;

        try
        {
            for (int i = 0; i < sortedCurves.Count; i++)
            {
                currentIndex = i;
                currentCurve = sortedCurves[i];

                if (currentCurve is null)
                {
                    throw new InvalidOperationException($"Curve at index {i} is null after sorting.");
                }

                ModelCurve modelCurve = familyDoc.FamilyCreate.NewModelCurve(currentCurve, sketchPlane);

                if (modelCurve is null || modelCurve.GeometryCurve is null || modelCurve.GeometryCurve.Reference is null)
                {
                    throw new InvalidOperationException($"Failed to create model curve or get its reference for curve {i}.");
                }

                profile.Append(modelCurve.GeometryCurve.Reference);
            }
        }
        catch (Exception ex)
        {
            string curveInfo = currentCurve is null
                ? "unknown"
                : $"Type: {currentCurve.GetType().Name}, Length: {currentCurve.Length:F3}";

            throw new InvalidOperationException($"Failed to create model curve for curve {currentIndex} ({curveInfo}). Error: {ex.Message}", ex);
        }

        if (profile.Size != sortedCurves.Count)
        {
            throw new InvalidOperationException($"Profile reference count ({profile.Size}) doesn't match sorted curves count ({sortedCurves.Count}).");
        }

        return profile;
    }

    private static double GetAverageElevation(IList<Curve> curves)
    {
        if (curves is null || curves.Count == 0)
        {
            return 0;
        }

        double sum = 0;
        int count = 0;

        foreach (Curve curve in curves)
        {
            if (curve is null)
            {
                continue;
            }

            sum += curve.GetEndPoint(0).Z;
            sum += curve.GetEndPoint(1).Z;
            count += 2;
        }

        return count == 0 ? 0 : sum / count;
    }

    private static IList<Curve> ProjectCurvesToPlane(IList<Curve> curves, Plane plane)
    {
        List<Curve> projected = new(curves.Count);

        foreach (Curve curve in curves)
        {
            if (curve is null)
            {
                continue;
            }

            projected.Add(ProjectCurveToPlane(curve, plane));
        }

        return projected;
    }

    private static Curve ProjectCurveToPlane(Curve curve, Plane plane)
    {
        XYZ normal = plane.Normal;
        XYZ origin = plane.Origin;

        switch (curve)
        {
            case Line:
            {
                XYZ start = ProjectPointToPlane(curve.GetEndPoint(0), origin, normal);
                XYZ end = ProjectPointToPlane(curve.GetEndPoint(1), origin, normal);
                return start.DistanceTo(end) > 0 ? Line.CreateBound(start, end) : curve;
            }
            case Arc arc:
            {
                XYZ start = ProjectPointToPlane(arc.GetEndPoint(0), origin, normal);
                XYZ end = ProjectPointToPlane(arc.GetEndPoint(1), origin, normal);
                XYZ mid = ProjectPointToPlane(arc.Evaluate(0.5, true), origin, normal);

                try
                {
                    return Arc.Create(start, end, mid);
                }
                catch
                {
                    return curve;
                }
            }
            default:
                return curve;
        }
    }

    private static XYZ ProjectPointToPlane(XYZ point, XYZ planeOrigin, XYZ planeNormal)
    {
        XYZ normal = planeNormal.Normalize();
        double signedDistance = (point - planeOrigin).DotProduct(normal);
        return point - normal.Multiply(signedDistance);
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
