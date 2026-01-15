using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CommonUtils.Commands;
using CommonUtils.UI;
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
        UIDocument? uidoc = context.UiDocument;
        Document? doc = uidoc?.Document;

        if (doc is not null)
        {
            try
            {
                SiteLayoutParametersViewModel viewModel = new();
                SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();
                SiteLayoutParametersWindow window = new(viewModel);

                viewModel.LoadParameters(savedParams);

                window.SetOwnerWindow();

                if (true == window.ShowDialog())
                {
                    SiteLayoutParameters parameters = viewModel.GetParameters();

                    SettingsService.SaveParameters(parameters);

                    IList<Curve>? curves = SelectBoundaryLines(uidoc!);

                    if (curves == null || curves.Count == 0)
                    {
                        _logger.LogWarning("No boundary lines selected");
                        context.Message = "Линии не выбраны";
                        context.Result = Result.Cancelled;
                        return;
                    }

                    _logger.LogInformation("Selected {CurveCount} boundary lines", curves.Count);

                    Level baseLevel = GetBaseLevel(doc);

                    _logger.LogInformation("Base level: {LevelName}", baseLevel.Name);

                    MassCreationService service = context.ServiceProvider.GetRequiredService<MassCreationService>();
                    View activeView = uidoc!.ActiveView;
                    FamilyInstance? massInstance = service.CreateSiteLayoutMass(doc, curves, parameters, baseLevel, activeView);

                    _logger.LogInformation("Mass created successfully. ID={MassId}", massInstance?.Id);
                    context.Message = $"Mass создан успешно! ID={massInstance?.Id}";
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
            finally
            {
                if (uidoc!.Application is UIApplication uiapp)
                {
                    PressShowMassButton(uiapp);
                }
            }
        }
    }


    private static void PressShowMassButton(UIApplication uiapp)
    {
        RevitCommandId commandId = RevitCommandId.LookupCommandId("ID_SHOW_MASS_STANDARD");

        if (uiapp.CanPostCommand(commandId))
        {
            uiapp.PostCommand(commandId);
        }
    }


    private static IList<Curve>? SelectBoundaryLines(UIDocument uiDoc)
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