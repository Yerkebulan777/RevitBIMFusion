using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit;
using RevitUtils.Helpers;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.Views;
using System.Windows.Interop;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger, MassCreationService massService) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly MassCreationService _massService = massService ?? throw new ArgumentNullException(nameof(massService));

    public Result Execute(CommandContext context, out string message)
    {
        UIDocument uidoc = CommandContext.UiApplication.ActiveUIDocument;
        UIApplication uiapp = CommandContext.UiApplication;
        View? activeView = uidoc.ActiveView;
        Document? doc = uidoc.Document;
        message = string.Empty;

        ArgumentNullException.ThrowIfNull(doc, nameof(doc));
        ArgumentNullException.ThrowIfNull(uiapp, nameof(uiapp));
        ArgumentNullException.ThrowIfNull(activeView, nameof(activeView));

        try
        {
            Context.SuppressFailures();

            EnsureLandAreaGlobalParameter(doc);

            if (TryGetSelection(uidoc, out FamilyInstance? selectedMass, out IList<Curve>? сurves, out message))
            {
                Level? baseLevel = CollectorHelper.GetBaseLevel(doc);

                if (selectedMass is FamilyInstance existingMass)
                {
                    SiteLayoutParameters? extractedParams = ExtractParametersFromMass(existingMass);

                    if (extractedParams != null)
                    {
                        SiteLayoutParameters? resultParameters = null;
                        bool? dialogResult = ShowParametersWindow(extractedParams, isLocked: true, out resultParameters);

                        if (dialogResult == true && resultParameters is not null)
                        {
                            _massService.ApplySiteLayoutToExistingMass(doc, existingMass, resultParameters, activeView);
                            _logger.LogInformation("Applied to existing mass. ID={MassId}", existingMass?.Id);
                            SettingsService.SaveParameters(resultParameters);
                        }
                        else
                        {
                            _logger.LogInformation("User cancelled parameter window");
                            message = "Операция отменена пользователем.";
                            return Result.Cancelled;
                        }
                    }
                    else
                    {
                        _logger.LogWarning("Failed to extract parameters from mass family. ID={MassId}", existingMass?.Id);
                        message = "Не удалось извлечь параметры из выбранного семейства формы.";
                        return Result.Failed;
                    }
                }

                if (сurves is not null)
                {
                    SiteLayoutParameters savedParams = SettingsService.LoadLastParameters();

                    bool? dialogResult = ShowParametersWindow(savedParams, isLocked: false, out SiteLayoutParameters? resultParameters);

                    if (dialogResult == true && resultParameters is not null)
                    {
                        if (baseLevel is null)
                        {
                            _logger.LogWarning("Base level not found for mass creation.");
                            message = "Не удалось найти базовый уровень для создания формы.";
                            return Result.Failed;
                        }

                        FamilyInstance? createdMass = _massService.CreateMass(doc, сurves, resultParameters, baseLevel, activeView);
                        _logger.LogInformation("Mass created successfully. ID={MassId}", createdMass?.Id);
                        SettingsService.SaveParameters(resultParameters);
                    }
                    else
                    {
                        _logger.LogInformation("User cancelled parameter window");
                        message = "Операция отменена пользователем.";
                        return Result.Cancelled;
                    }
                }

                return Result.Succeeded;
            }

            _logger.LogWarning("Invalid selection: {SelectionMessage}", message);
            return Result.Cancelled;
        }
        finally
        {
            Context.RestoreFailures();
            PressShowMassButton(uiapp);
        }
    }


    private bool TryGetSelection(UIDocument uiDoc, out FamilyInstance? mass, out IList<Curve>? сurves, out string message)
    {
        mass = null;
        сurves = null;
        message = "Выберите одну форму или замкнутые линии границ здания.";

        ICollection<ElementId> selectedIds = uiDoc.Selection.GetElementIds();

        switch (selectedIds.Count)
        {
            case 1 when TryGetSelectedMass(uiDoc, selectedIds, out mass):
                _logger.LogInformation("Selected createdMass existingMass: {MassId}", mass!.Id);
                message = string.Empty;
                return true;
            case >= 3 when TryGetSelectedCurves(uiDoc, selectedIds, out сurves):
                _logger.LogInformation("Selected {CurveCount} curves.", сurves!.Count);
                message = string.Empty;
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetSelectedMass(UIDocument uiDoc, ICollection<ElementId> selectedIds, out FamilyInstance? massInstance)
    {
        massInstance = null;

        Element? element = uiDoc.Document.GetElement(selectedIds.FirstOrDefault());

        return element is not null && TryGetMassInstance(element, out massInstance);
    }

    private static bool TryGetSelectedCurves(UIDocument uiDoc, ICollection<ElementId> selectedIds, out IList<Curve>? curves)
    {
        curves = [];

        foreach (ElementId elementId in selectedIds.Cast<ElementId>())
        {
            Element? element = uiDoc.Document.GetElement(elementId);

            if (element is CurveElement curveElement)
            {
                curves.Add(curveElement.GeometryCurve);
            }

            if (element is ModelCurve modelCurve)
            {
                curves.Add(modelCurve.GeometryCurve);
            }
        }

        return curves.Count > 3;
    }

    private static bool TryGetMassInstance(Element element, out FamilyInstance? massInstance)
    {
        if (element is FamilyInstance familyInstance)
        {
            Category category = familyInstance.Category;

            if (category.Id == new ElementId(BuiltInCategory.OST_Mass))
            {
                massInstance = familyInstance;
                return true;
            }

            if (category.Id == new ElementId(BuiltInCategory.OST_MassForm))
            {
                massInstance = familyInstance;
                return true;
            }
        }

        massInstance = null;
        return false;
    }


    private void EnsureLandAreaGlobalParameter(Document doc)
    {
        const string landAreaParameterName = "Площадь земельного участка";

        GlobalParameter globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, landAreaParameterName, SpecTypeId.Area, 0);

        _logger.LogDebug("Ensured global parameter '{ParameterName}' exists.", globalParameter.Name);

        // TODO: Bind this global parameter to the target family parameter (details to be уточнены).
    }

    private static void PressShowMassButton(UIApplication uiapp)
    {
        RevitCommandId commandId = RevitCommandId.LookupCommandId("ID_SHOW_MASS_STANDARD");

        if (uiapp.CanPostCommand(commandId))
        {
            uiapp.PostCommand(commandId);
        }
    }

    private static SiteLayoutParameters? ExtractParametersFromMass(FamilyInstance massInstance)
    {
        FamilySymbol familySymbol = massInstance.Symbol;

        Parameter? totalFloorsParam = familySymbol.LookupParameter("Этажность");
        Parameter? parapetParam = familySymbol.LookupParameter("Высота парапета");
        Parameter? firstFloorParam = familySymbol.LookupParameter("Высота 1 этаж");
        Parameter? typicalFloorParam = familySymbol.LookupParameter("Высота типовой этаж");

        ArgumentNullException.ThrowIfNull(totalFloorsParam, "Параметр 'Этажность' не найден.");
        ArgumentNullException.ThrowIfNull(parapetParam, "Параметр 'Высота парапета' не найден.");
        ArgumentNullException.ThrowIfNull(firstFloorParam, "Параметр 'Высота 1 этаж' не найден.");
        ArgumentNullException.ThrowIfNull(typicalFloorParam, "Параметр 'Высота типовой этаж' не найден.");

        return new SiteLayoutParameters
        {
            TotalFloorsCount = totalFloorsParam.AsInteger(),
            ParapetHeightMm = UnitManager.FootToMm(parapetParam.AsDouble()),
            FirstFloorHeightMm = UnitManager.FootToMm(firstFloorParam.AsDouble()),
            TypicalFloorHeightMm = UnitManager.FootToMm(typicalFloorParam.AsDouble()),
        };
    }

    private bool? ShowParametersWindow(SiteLayoutParameters parameters, bool isLocked, out SiteLayoutParameters? result)
    {
        result = null;

        if (ServiceProviderAccessor.Services is null)
        {
            throw new InvalidOperationException("DI контейнер не инициализирован. ServiceProviderAccessor.Services == null.");
        }

        SiteLayoutParametersWindow window = ServiceProviderAccessor.Services.GetRequiredService<SiteLayoutParametersWindow>();
        SetRevitOwnerWindow(window);

        window.ViewModel.LoadParameters(parameters);
        window.ViewModel.IsLocked = isLocked;

        bool? dialogResult = window.ShowDialog();
        if (dialogResult == true)
        {
            result = window.ViewModel.GetParameters();
        }

        return dialogResult;
    }

    private static void SetRevitOwnerWindow(System.Windows.Window window)
    {
        IntPtr revitHandle = CommandContext.UiApplication.MainWindowHandle;
        if (revitHandle == IntPtr.Zero)
        {
            return;
        }

        WindowInteropHelper helper = new(window)
        {
            Owner = revitHandle
        };
    }



}
