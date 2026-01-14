using Autodesk.Revit.DB;
using SiteLayout.Models;
using System.IO;

namespace SiteLayout.Services
{
    public class MassCreationService
    {
        public FamilyInstance CreateParametricMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel)
        {
            // Получение пути к шаблону семейства Mass
            string templatePath = GetMassTemplatePath(doc.Application);

            if (string.IsNullOrEmpty(templatePath))
            {
                throw new FileNotFoundException("Шаблон семейства Mass не найден. Убедитесь, что контент Revit установлен.");
            }

            // Создание нового документа семейства
            Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

            using (Transaction famTrans = new(familyDoc, "Create Mass Form"))
            {
                _ = famTrans.Start();

                // Создание CurveLoop из выбранных линий
                CurveLoop curveLoop = CreateCurveLoop(boundaryCurves, familyDoc);

                // Создание Extrusion
                SketchPlane sketchPlane = CreateSketchPlane(familyDoc);
                double totalHeight = parameters.TotalHeight / 304.8; // мм в футы
                _ = CreateExtrusion(familyDoc, curveLoop, sketchPlane, totalHeight);

                // Добавление параметров
                AddFamilyParameters(familyDoc, parameters);

                _ = famTrans.Commit();
            }

            FamilyInstance? massInstance = null;

            using (Transaction trans = new(doc, "Create Parametric Mass"))
            {
                _ = trans.Start();

                // Загрузка семейства в проект
                Family family = familyDoc.LoadFamily(doc, new FamilyLoadOptions());

                FamilySymbol? symbol = GetFirstFamilySymbol(family, doc);

                if (symbol != null)
                {
                    if (!symbol.IsActive)
                    {
                        symbol.Activate();
                        doc.Regenerate();
                    }

                    // Создание экземпляра семейства
                    massInstance = doc.Create.NewFamilyInstance(
                        XYZ.Zero,
                        symbol,
                        baseLevel,
                        Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                }

                _ = trans.Commit();
            }

            _ = familyDoc.Close(false);

            return massInstance ?? throw new InvalidOperationException("Не удалось создать экземпляр семейства Mass.");
        }

        private string GetMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app)
        {
            string templatePath = app.FamilyTemplatePath;
            if (Directory.Exists(templatePath))
            {
                // Поиск шаблона: Metric Mass.rft или локализованные версии
                // Ищем рекурсивно, так как шаблоны могут быть в подпапках (например, Conceptual Mass)
                string[] files = Directory.GetFiles(templatePath, "*.rft", SearchOption.AllDirectories);
                string? massTemplate = files.FirstOrDefault(f =>
                    Path.GetFileName(f).IndexOf("Metric Mass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    Path.GetFileName(f).IndexOf("Метрическая система, формообразующий элемент", StringComparison.OrdinalIgnoreCase) >= 0);

                // Если не нашли специфичный, ищем любой с Mass / формообразующий
                massTemplate ??= files.FirstOrDefault(f =>
                       Path.GetFileName(f).IndexOf("Mass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       Path.GetFileName(f).IndexOf("формообразующий", StringComparison.OrdinalIgnoreCase) >= 0);

                if (!string.IsNullOrEmpty(massTemplate))
                {
                    return massTemplate;
                }
            }
            return string.Empty;
        }

        private FamilySymbol? GetFirstFamilySymbol(Family family, Document doc)
        {
            foreach (ElementId id in family.GetFamilySymbolIds())
            {
                return doc.GetElement(id) as FamilySymbol;
            }
            return null;
        }

        private CurveLoop CreateCurveLoop(IList<Curve> curves, Document familyDoc)
        {
            // Сортировка кривых для создания непрерывного контура
            IList<Curve> sortedCurves = SortCurvesContiguous(curves);

            CurveLoop curveLoop = new();
            foreach (Curve curve in sortedCurves)
            {
                // Трансформация координат в систему семейства
                Curve transformedCurve = TransformCurveToFamily(curve);
                curveLoop.Append(transformedCurve);
            }
            return curveLoop;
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
                Curve last = sorted[sorted.Count - 1];
                XYZ endPoint = last.GetEndPoint(1);

                bool found = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    Curve next = remaining[i];

                    // Проверка начала следующей кривой (совпадает с концом предыдущей)
                    if (next.GetEndPoint(0).IsAlmostEqualTo(endPoint))
                    {
                        sorted.Add(next);
                        remaining.RemoveAt(i);
                        found = true;
                        break;
                    }
                    // Проверка конца следующей кривой (совпадает с концом предыдущей) -> разворот
                    else if (next.GetEndPoint(1).IsAlmostEqualTo(endPoint))
                    {
                        sorted.Add(next.CreateReversed());
                        remaining.RemoveAt(i);
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    // Если контур прерывается, пытаемся найти в обратную сторону или выбрасываем исключение
                    throw new InvalidOperationException("Выбранные линии не образуют непрерывный контур. Проверьте стыковку линий.");
                }
            }

            return sorted;
        }

        private Curve TransformCurveToFamily(Curve curve)
        {
            // Проецирование на плоскость Z=0 (SketchPlane семейства)
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);

            XYZ start0 = new(start.X, start.Y, 0);
            XYZ end0 = new(end.X, end.Y, 0);

            if (curve is Arc arc)
            {
                XYZ mid = arc.Evaluate(0.5, true);
                XYZ mid0 = new(mid.X, mid.Y, 0);
                try
                {
                    return Arc.Create(start0, end0, mid0);
                }
                catch
                {
                    // Fallback to Line if Arc creation fails (e.g. collinear points)
                    return Line.CreateBound(start0, end0);
                }
            }

            return Line.CreateBound(start0, end0);
        }

        private SketchPlane CreateSketchPlane(Document familyDoc)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
            return SketchPlane.Create(familyDoc, plane);
        }

        private Extrusion CreateExtrusion(
            Document familyDoc,
            CurveLoop profile,
            SketchPlane sketchPlane,
            double height)
        {
            // Fix: Convert CurveLoop to CurveArrArray for FamilyItemFactory
            CurveArrArray curveArrArray = new();
            CurveArray curveArray = new();
            foreach (Curve curve in profile)
            {
                curveArray.Append(curve);
            }
            curveArrArray.Append(curveArray);

            Extrusion extrusion = familyDoc.FamilyCreate.NewExtrusion(
                true,
                curveArrArray,
                sketchPlane,
                height);

            return extrusion;
        }

        private void AddFamilyParameters(Document familyDoc, SiteLayoutParameters parameters)
        {
            FamilyManager famManager = familyDoc.FamilyManager;

            // Fix: Use GroupTypeId and SpecTypeId for Revit 2025
            FamilyParameter firstFloorParam = famManager.AddParameter(
                "Высота_1_Этаж",
                GroupTypeId.Geometry,
                SpecTypeId.Length,
                false);

            FamilyParameter typicalFloorParam = famManager.AddParameter(
                "Высота_Типовой_Этаж",
                GroupTypeId.Geometry,
                SpecTypeId.Length,
                false);

            FamilyParameter floorsCountParam = famManager.AddParameter(
                "Количество_Типовых_Этажей",
                GroupTypeId.Geometry,
                SpecTypeId.Int.Integer,
                false);

            // Установка значений
            famManager.Set(firstFloorParam, parameters.FirstFloorHeight / 304.8);
            famManager.Set(typicalFloorParam, parameters.TypicalFloorHeight / 304.8);
            famManager.Set(floorsCountParam, parameters.TypicalFloorsCount);
        }

        private class FamilyLoadOptions : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = true;
                return true;
            }

            public bool OnSharedFamilyFound(
                Family sharedFamily,
                bool familyInUse,
                out FamilySource source,
                out bool overwriteParameterValues)
            {
                source = FamilySource.Family;
                overwriteParameterValues = true;
                return true;
            }
        }
    }
}
