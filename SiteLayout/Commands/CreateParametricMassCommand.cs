using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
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
            var uiApp = commandData.Application;
            var uiDoc = uiApp.ActiveUIDocument;
            var doc = uiDoc.Document;

            try
            {
                var log = new StringBuilder();
                log.AppendLine("→ Запуск создания параметрического Mass");

                // 1. Загрузка сохранённых параметров
                var savedParams = SettingsService.LoadLastParameters();
                var viewModel = new MassParametersViewModel();
                viewModel.LoadParameters(savedParams);

                // 2. Показ окна ввода параметров
                var window = new MassParametersWindow(viewModel);
                if (window.ShowDialog() != true)
                {
                    log.AppendLine("✕ Отменено пользователем");
                    TaskDialog.Show("Отмена", log.ToString());
                    return Result.Cancelled;
                }

                var parameters = viewModel.GetParameters();
                SettingsService.SaveParameters(parameters);
                log.AppendLine($"✓ Параметры: 1й этаж={parameters.FirstFloorHeight}мм, " +
                    $"Типовой={parameters.TypicalFloorHeight}мм, " +
                    $"Этажей={parameters.TypicalFloorsCount}, " +
                    $"Всего={parameters.TotalHeight}мм");

                // 3. Выбор линий пользователем
                var curves = SelectBoundaryLines(uiDoc);
                if (curves == null || curves.Count == 0)
                {
                    log.AppendLine("✕ Линии не выбраны");
                    TaskDialog.Show("Ошибка", log.ToString());
                    return Result.Cancelled;
                }
                log.AppendLine($"✓ Выбрано линий: {curves.Count}");

                // 4. Получение базового уровня
                var baseLevel = GetBaseLevel(doc);
                log.AppendLine($"✓ Базовый уровень: {baseLevel.Name}");

                // 5. Создание Mass
                var service = new MassCreationService(doc);
                var massInstance = service.CreateParametricMass(curves, parameters, baseLevel);

                log.AppendLine($"✓ Mass создан успешно! ID={massInstance.Id}");
                TaskDialog.Show("Успех", log.ToString());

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
                TaskDialog.Show("Ошибка", message);
                return Result.Failed;
            }
        }

        private IList<Curve> SelectBoundaryLines(UIDocument uiDoc)
        {
            var selection = uiDoc.Selection;
            var curves = new List<Curve>();

            try
            {
                var selectedRefs = selection.PickObjects(
                    ObjectType.Element,
                    new LineSelectionFilter(),
                    "Выберите линии для границы Mass");

                foreach (var reference in selectedRefs)
                {
                    var element = uiDoc.Document.GetElement(reference);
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
                return elem is CurveElement || elem is ModelCurve;
            }

            public bool AllowReference(Reference reference, XYZ position)
            {
                return false;
            }
        }
    }
}
