using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.ViewModels;
using SiteLayout.Views;
using System.Text;

namespace SiteLayout.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class CreateParametricMassCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIApplication uiApp = commandData.Application;
            UIDocument uiDoc = uiApp.ActiveUIDocument;
            Document doc = uiDoc.Document;

            try
            {
                StringBuilder log = new();
                _ = log.AppendLine("→ Запуск создания параметрического Mass");

                // 1. Загрузка сохранённых параметров
                MassParameters savedParams = SettingsService.LoadLastParameters();
                MassParametersViewModel viewModel = new();
                viewModel.LoadParameters(savedParams);

                // 2. Показ окна ввода параметров
                MassParametersWindow window = new(viewModel);
                if (window.ShowDialog() != true)
                {
                    _ = log.AppendLine("✕ Отменено пользователем");
                    _ = TaskDialog.Show("Отмена", log.ToString());
                    return Result.Cancelled;
                }

                MassParameters parameters = viewModel.GetParameters();
                SettingsService.SaveParameters(parameters);
                _ = log.AppendLine($"✓ Параметры: 1й этаж={parameters.FirstFloorHeight}мм, " +
                    $"Типовой={parameters.TypicalFloorHeight}мм, " +
                    $"Этажей={parameters.TypicalFloorsCount}, " +
                    $"Всего={parameters.TotalHeight}мм");

                // 3. Выбор линий пользователем
                IList<Curve>? curves = SelectBoundaryLines(uiDoc);

                if (curves == null || curves.Count == 0)
                {
                    _ = log.AppendLine("✕ Линии не выбраны");
                    _ = TaskDialog.Show("Ошибка", log.ToString());
                    return Result.Cancelled;
                }
                _ = log.AppendLine($"✓ Выбрано линий: {curves.Count}");

                // 4. Получение базового уровня
                Level baseLevel = GetBaseLevel(doc);
                _ = log.AppendLine($"✓ Базовый уровень: {baseLevel.Name}");

                // 5. Создание Mass
                MassCreationService service = new(doc);
                FamilyInstance massInstance = service.CreateParametricMass(curves, parameters, baseLevel);

                _ = log.AppendLine($"✓ Mass создан успешно! ID={massInstance.Id}");
                _ = TaskDialog.Show("Успех", log.ToString());

                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                message = "Операция отменена пользователем";
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                message = $"Ошибка: {ex.Message}\n{ex.StackTrace}";
                _ = TaskDialog.Show("Ошибка", message);
                return Result.Failed;
            }
        }

        private IList<Curve>? SelectBoundaryLines(UIDocument uiDoc)
        {
            Selection selection = uiDoc.Selection;
            List<Curve> curves = [];

            try
            {
                IList<Reference> selectedRefs = selection.PickObjects(ObjectType.Element, new LineSelectionFilter(), "Выберите линии для границы Mass");

                foreach (Reference? reference in selectedRefs)
                {
                    Element element = uiDoc.Document.GetElement(reference);
                    if (element is CurveElement curveElement)
                    {
                        curves.Add(curveElement.GeometryCurve);
                    }
                    else if (element is ModelCurve modelCurve)
                    {
                        curves.Add(modelCurve.GeometryCurve);
                    }
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return null;
            }

            return curves;
        }

        private Level GetBaseLevel(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .FirstOrDefault();
        }

        private class LineSelectionFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem)
            {
                return elem is CurveElement or ModelCurve;
            }

            public bool AllowReference(Reference reference, XYZ position)
            {
                return false;
            }
        }
    }
}
