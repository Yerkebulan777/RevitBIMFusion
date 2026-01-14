using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using CommonUtils.Compatibility;
using RevitUtils.Helpers;
using SiteLayout.Models;
using System.Diagnostics;
using System.IO;

namespace SiteLayout.Services
{
    public class MassCreationService
    {
        public FamilyInstance? CreateSiteLayoutMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel, View? activeView = null)
        {
            string templatePath = GetMassTemplatePath(doc.Application);

            if (string.IsNullOrEmpty(templatePath) || !File.Exists(templatePath))
            {
                throw new Exception("Шаблон формообразующего элемента не найден.");
            }

            // 2. Создаем новый документ семейства на базе шаблона (в памяти)
            Document familyDoc = doc.Application.NewFamilyDocument(templatePath);

            // 3. Создаем геометрию внутри семейства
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

            // 5. Размещаем экземпляр семейства в проекте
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
                EnableMassVisibilityOnView(activeView);
                _ = visibilityTrans.Commit();
            }

            return massInstance;
        }

        // Вспомогательный класс для загрузки семейства
        public class FamilyLoadOptions : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = true;
                return true;
            }

            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
            {
                source = FamilySource.Family;
                overwriteParameterValues = true;
                return true;
            }
        }


        private string GetMassTemplatePath(Autodesk.Revit.ApplicationServices.Application app)
        {
            string templateFolder = app.FamilyTemplatePath;

            if (Directory.Exists(templateFolder))
            {
                DirectoryInfo directoryInfo = new(templateFolder!);

                string[] familyFiles = Directory.GetFiles(directoryInfo.Parent.FullName, "*.rft", SearchOption.AllDirectories);

                string finalTemplatePath = familyFiles.FirstOrDefault(f => f.Contains("формообразующий элемент"));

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
                Curve last = sorted[sorted.Count - 1];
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


        /// <summary>
        /// Включает видимость формообразующих элементов (Mass) на указанном виде.
        /// Поддерживает View3D и ViewPlan.
        /// </summary>
        /// <param name="view">Вид, на котором нужно включить видимость Mass</param>
        /// <returns>true если видимость успешно включена, false в противном случае</returns>
        public static bool EnableMassVisibilityOnView(View view)
        {
            if (view.IsTemplate || !view.IsValidObject)
            {
                Debug.WriteLine("View is template or invalid - skipping mass visibility.");
                return false;
            }

            // Mass visibility поддерживается только на 3D видах и планах
            if (view is not View3D and not ViewPlan)
            {
                Debug.WriteLine($"View type {view.GetType().Name} does not support mass visibility.");
                return false;
            }

            Document doc = view.Document;
            bool modified = false;

            // 1. Включаем глобальный параметр отображения Mass на виде
            Parameter showMassParam = view.get_Parameter(BuiltInParameter.VIEW_SHOW_MASSING);

            if (showMassParam is { IsReadOnly: false, HasValue: true })
            {
                int currentValue = showMassParam.AsInteger();

                if (currentValue != 1)
                {
                    modified = showMassParam.Set(1);
                    Debug.WriteLine($"VIEW_SHOW_MASSING set to 1: {modified}");
                }
            }

            // 2. Включаем видимость категорий Mass
            modified |= SetCategoryVisibleSafe(view, BuiltInCategory.OST_Mass);
            modified |= SetCategoryVisibleSafe(view, BuiltInCategory.OST_MassFloor);
            modified |= SetCategoryVisibleSafe(view, BuiltInCategory.OST_MassTags);

            // 3. Regenerate для применения изменений
            if (modified)
            {
                doc.Regenerate();
                Debug.WriteLine("Document regenerated after mass visibility changes.");
            }

            return modified;
        }

        private static bool SetCategoryVisibleSafe(View view, BuiltInCategory category)
        {
            try
            {
                Category cat = Category.GetCategory(view.Document, category);

                if (cat is null)
                {
                    return false;
                }

                ElementId catId = cat.Id;

                if (!view.CanCategoryBeHidden(catId))
                {
                    return false;
                }

                if (view.GetCategoryHidden(catId))
                {
                    view.SetCategoryHidden(catId, false);
                    Debug.WriteLine($"Category {category} visibility enabled.");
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
}
