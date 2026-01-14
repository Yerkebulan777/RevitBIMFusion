using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.ViewModels;
using SiteLayout.Views;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public const string CommandName = nameof(SiteLayoutHandler);

    string ICommandHandler.CommandName => CommandName;

    public void Execute(CommandContext context)
    {
        try
        {
            _logger.LogInformation("Starting parametric mass creation");

            UIDocument? uiDoc = context.UiDocument;

            if (uiDoc is not null)
            {
                Document doc = uiDoc.Document;

                // 1. Загрузка сохранённых параметров
                SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();
                SiteLayoutParametersViewModel viewModel = new();
                viewModel.LoadParameters(savedParams);

                // 2. Показ окна ввода параметров
                SiteLayoutParametersWindow window = new(viewModel);
                if (window.ShowDialog() != true)
                {
                    _logger.LogInformation("Mass creation cancelled by user");
                    context.Message = "Отменено пользователем";
                    context.Result = Result.Cancelled;
                    return;
                }

                SiteLayoutParameters parameters = viewModel.GetParameters();
                SettingsService.SaveParameters(parameters);

                _logger.LogInformation("Parameters: FirstFloor={FirstFloor}mm, Typical={Typical}mm, Floors={Floors}, Total={Total}mm",
                    parameters.FirstFloorHeight, parameters.TypicalFloorHeight, parameters.TypicalFloorsCount, parameters.TotalHeight);

                // 3. Выбор линий пользователем
                IList<Curve>? curves = SelectBoundaryLines(uiDoc);
                if (curves == null || curves.Count == 0)
                {
                    _logger.LogWarning("No boundary lines selected");
                    context.Message = "Линии не выбраны";
                    context.Result = Result.Cancelled;
                    return;
                }

                _logger.LogInformation("Selected {CurveCount} boundary lines", curves.Count);

                // 4. Получение базового уровня
                Level baseLevel = GetBaseLevel(doc);
                _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

                // 5. Создание Mass
                MassCreationService service = context.ServiceProvider.GetRequiredService<MassCreationService>();
                FamilyInstance massInstance = CreateMass(doc, service, curves, parameters, baseLevel);

                _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance.Id);
                context.Message = $"Mass создан успешно! ID={massInstance.Id}";
                context.Result = Result.Succeeded;
            }
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            _logger.LogInformation("Operation cancelled by user");
            context.Message = "Операция отменена пользователем";
            context.Result = Result.Cancelled;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create parametric mass");
            context.Message = $"Ошибка: {ex.Message}";
            context.Result = Result.Failed;
        }
    }

    private FamilyInstance CreateMass(Document doc, MassCreationService service, IList<Curve> curves, SiteLayoutParameters parameters, Level baseLevel)
    {
        using Transaction transaction = new(doc, "Create Parametric Mass");

        _ = transaction.Start();

        try
        {
            FamilyInstance massInstance = service.CreateParametricMass(curves, parameters, baseLevel);

            _ = transaction.Commit();

            return massInstance;
        }
        catch
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
            {
                _ = transaction.RollBack();
            }
            throw;
        }
    }

    private static IList<Curve>? SelectBoundaryLines(UIDocument uiDoc)
    {
        Selection selection = uiDoc.Selection;
        List<Curve> curves = [];

        try
        {
            IList<Reference> selectedRefs = selection.PickObjects(
                ObjectType.Element,
                new LineSelectionFilter(),
                "Выберите линии для границы Mass");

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

    private static Level GetBaseLevel(Document doc)
    {
        return new FilteredElementCollector(doc)
            .OfClass(typeof(Level))
            .Cast<Level>()
            .OrderBy(l => l.Elevation)
            .FirstOrDefault()!;
    }

    private sealed class LineSelectionFilter : ISelectionFilter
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