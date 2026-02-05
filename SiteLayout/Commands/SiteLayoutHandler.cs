using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CommonUtils.Commands;
using CommonUtils.Guards;
using CommonUtils.Hosting;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit;
using RevitUtils.Helpers;
using SiteLayout.Models;
using SiteLayout.Services;
using SiteLayout.ViewModels;
using SiteLayout.Views;
using System.Globalization;

namespace SiteLayout.Commands;

public sealed class SiteLayoutHandler(ILogger<SiteLayoutHandler> logger, MassCreationService massService) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly MassCreationService _service = massService ?? throw new ArgumentNullException(nameof(massService));

    public Result Execute(CommandContext context, out string message)
    {
        UIDocument uidoc = CommandContext.UiApplication.ActiveUIDocument;
        UIApplication uiapp = CommandContext.UiApplication;
        View? activeView = uidoc.ActiveView;
        Document? doc = uidoc.Document;
        message = string.Empty;

        FamilyInstance? instanceMass = null;
        SiteLayoutParameters? resultParameters = null;

        if (doc is null)
        {
            throw new ArgumentNullException(nameof(doc));
        }
        if (uiapp is null)
        {
            throw new ArgumentNullException(nameof(uiapp));
        }
        if (activeView is null)
        {
            throw new ArgumentNullException(nameof(activeView));
        }

        try
        {
            Context.SuppressFailures();

            EnsureLandAreaGlobalParameter(doc);

            SiteLayoutSelectionFilter filter = new();

            const string sms = "Выберите линии границ здания или форму";

            Reference firstReference = uidoc.Selection.PickObject(ObjectType.Element, filter, sms);

            Element? firstElement = doc.GetElement(firstReference.ElementId);

            List<Reference> selectedReferences = [firstReference];

            if (firstElement is CurveElement or ModelCurve)
            {
                const string additionalSms = "Выберите остальные линии границ здания";
                IList<Reference> additionalReferences = uidoc.Selection.PickObjects(ObjectType.Element, filter, additionalSms);
                selectedReferences.AddRange(additionalReferences);
            }

            ICollection<ElementId> selectedIds = new HashSet<ElementId>(selectedReferences.Select(r => r.ElementId));

            if (selectedIds.Count == 0)
            {
                message = "Не выбрано!";
                return Result.Cancelled;
            }

            if (TryGetSelection(uidoc, selectedIds, out FamilyInstance? selectedMass, out IList<Curve>? сurves, out message))
            {
                Level baseLevel = LevelHelper.GetBaseLevel(doc);

                if (selectedMass is FamilyInstance existingMass)
                {
                    SiteLayoutParameters? existingParams = GetParametersFromMass(existingMass);

                    if (ShowParametersWindow(existingParams, existingMass, isLocked: false, (p) => ApplyParametersToMass(doc, existingMass, p), out resultParameters))
                    {
                        _logger.LogInformation("Applied to existing mass. ID={MassId}", existingMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                        instanceMass = existingMass;
                    }
                }

                if (сurves is IList<Curve> curveList && curveList.Count > 3)
                {
                    SiteLayoutParameters? loadedParams = SettingsService.LoadLastParameters();

                    // Сначала создаем массу с начальными параметрами
                    FamilyInstance? createdMass = _service.CreateMass(doc, curveList, loadedParams!, baseLevel!);
                    _logger.LogInformation("Mass created successfully. ID={MassId}", createdMass?.Id);

                    if (createdMass is not null)
                    {
                        // Показываем окно с callback для мгновенного обновления
                        if (ShowParametersWindow(loadedParams, createdMass, isLocked: false, (p) => ApplyParametersToMass(doc, createdMass, p), out resultParameters))
                        {
                            SettingsService.SaveParameters(resultParameters!);
                            instanceMass = createdMass;
                        }
                        else
                        {
                            // Пользователь отменил - удаляем созданную массу
                            TransactionHelper.CreateTransaction(doc, "Удалить массу", () =>
                            {
                                doc.Delete(createdMass.Id);
                            });
                        }
                    }
                }

                /// Обновление параметров площади и привязка глобального параметра
                if (instanceMass is not null && resultParameters is not null)
                {
                    double footprintArea = RoundToNearest(UnitManager.FootSqToMeterSq(CalculateMassArea(instanceMass)), 50);
                    _logger.LogInformation("Start updating mass area {Area} m²", footprintArea);
                    MassHelper.CreateMassFloorOnBaseLevel(doc, instanceMass, baseLevel);
                    resultParameters.TotalBuildingAreaMeterSq = footprintArea;
                    BindLandAreaGlobalParameter(doc, instanceMass);
                    UpdateMassTypeName(instanceMass, activeView);
                }

                return Result.Succeeded;
            }

            _logger.LogWarning("Invalid selection: {SelectionMessage}", message);
            return Result.Cancelled;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            message = "Отменено пользователем.";
            _logger.LogInformation("Selection was canceled by the user.");
            return Result.Cancelled;
        }
        finally
        {
            Context.RestoreFailures();
            MassVisibilityHelper.EnableMassVisibility(activeView);
            MassVisibilityHelper.PressShowMassButton(uiapp);
        }
    }

    private bool TryGetSelection(UIDocument uiDoc, ICollection<ElementId> selectedIds, out FamilyInstance? mass, out IList<Curve>? сurves, out string message)
    {
        mass = null;
        сurves = null;
        message = "Выберите одну форму или замкнутые линии границ здания.";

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

    private static double CalculateMassArea(FamilyInstance massInstance)
    {
        double maxAreaSqFt = 0.0;

        Options options = new()
        {
            ComputeReferences = false,
            DetailLevel = ViewDetailLevel.Fine
        };

        GeometryElement? geometry = massInstance.get_Geometry(options);

        if (geometry is not null && geometry.IsElementGeometry)
        {
            foreach (GeometryObject geometryObject in geometry)
            {
                GeometryHelper.GetHorizontalFaceArea(geometryObject, ref maxAreaSqFt);
            }
        }

        return maxAreaSqFt;
    }

    private void EnsureLandAreaGlobalParameter(Document doc)
    {
        GlobalParameter? globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, ParameterConstants.LandAreaParameterName, SpecTypeId.Area);

        _logger.LogDebug("Ensured global parameter '{ParameterName}' exists.", globalParameter?.Name);
    }

    private void BindLandAreaGlobalParameter(Document doc, FamilyInstance massInstance)
    {
        Parameter? landAreaParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.SiteAreaParameterName);

        GlobalParameter? globalParam = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, ParameterConstants.LandAreaParameterName, SpecTypeId.Area);

        ArgumentGuard.ThrowIfNull(landAreaParam, $"Параметр '{ParameterConstants.SiteAreaParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(globalParam, $"Глобальный параметр '{ParameterConstants.LandAreaParameterName}' не найден.");

        TransactionHelper.CreateTransaction(doc, "Связь глобального параметра", () =>
        {
            bool success = GlobalParameterHelper.AssociateParameterWithGlobal(landAreaParam!, globalParam!.Id);

            if (success)
            {
                _logger.LogInformation("Bound global parameter '{GlobalParam}' to family parameter '{FamilyParam}'", ParameterConstants.LandAreaParameterName, ParameterConstants.SiteAreaParameterName);
            }
            else
            {
                _logger.LogWarning("Failed to bind global parameter '{GlobalParam}' to family parameter '{FamilyParam}'", ParameterConstants.LandAreaParameterName, ParameterConstants.SiteAreaParameterName);
            }
        });
    }

    private static SiteLayoutParameters? GetParametersFromMass(FamilyInstance massInstance)
    {
        // Существующие параметры
        Parameter? landArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.SiteAreaParameterName);
        Parameter? parapetParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.ParapetHeightParam);
        Parameter? totalFloorsParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TotalFloorsParam);
        Parameter? firstFloorParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.FirstFloorHeightParam);
        Parameter? totalBuildingArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TotalBuildingAreaParam);
        Parameter? typicalFloorParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TypicalFloorHeightParam);
        Parameter? builtInCommercialArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.BuiltInCommercialAreaParam);
        Parameter? attachedCommercialArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.AttachedCommercialAreaParam);
        Parameter? typicalFloorSaleableArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TypicalFloorSaleableAreaParam);

        // Проверки на null (выбросить исключение если параметр отсутствует)
        ArgumentGuard.ThrowIfNull(landArea, $"Параметр '{ParameterConstants.SiteAreaParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(parapetParam, $"Параметр '{ParameterConstants.ParapetHeightParam}' не найден.");
        ArgumentGuard.ThrowIfNull(totalFloorsParam, $"Параметр '{ParameterConstants.TotalFloorsParam}' не найден.");
        ArgumentGuard.ThrowIfNull(firstFloorParam, $"Параметр '{ParameterConstants.FirstFloorHeightParam}' не найден.");
        ArgumentGuard.ThrowIfNull(totalBuildingArea, $"Параметр '{ParameterConstants.TotalBuildingAreaParam}' не найден.");
        ArgumentGuard.ThrowIfNull(typicalFloorParam, $"Параметр '{ParameterConstants.TypicalFloorHeightParam}' не найден.");
        ArgumentGuard.ThrowIfNull(builtInCommercialArea, $"Параметр '{ParameterConstants.BuiltInCommercialAreaParam}' не найден.");
        ArgumentGuard.ThrowIfNull(attachedCommercialArea, $"Параметр '{ParameterConstants.AttachedCommercialAreaParam}' не найден.");
        ArgumentGuard.ThrowIfNull(typicalFloorSaleableArea, $"Параметр '{ParameterConstants.TypicalFloorSaleableAreaParam}' не найден.");

        // Маркер может отсутствовать
        return new SiteLayoutParameters
        {
            TotalFloorsCount = totalFloorsParam!.AsInteger(),
            ParapetHeightMm = UnitManager.FootToMm(parapetParam!.AsDouble()),
            FirstFloorHeightMm = UnitManager.FootToMm(firstFloorParam!.AsDouble()),
            TypicalFloorHeightMm = UnitManager.FootToMm(typicalFloorParam!.AsDouble()),
            TotalBuildingAreaMeterSq = UnitManager.FootSqToMeterSq(totalBuildingArea!.AsDouble()),
            BuiltInCommercialAreaSqM = UnitManager.FootSqToMeterSq(builtInCommercialArea!.AsDouble()),
            AttachedCommercialAreaSqM = UnitManager.FootSqToMeterSq(attachedCommercialArea!.AsDouble()),
            TypicalFloorSaleableAreaSqM = UnitManager.FootSqToMeterSq(typicalFloorSaleableArea!.AsDouble()),
        };
    }

    private static void ApplyParametersToMass(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        FamilySymbol? symbol = massInstance.Symbol;

        if (symbol is not null)
        {
            double parapetHeightMm = RoundToNearest(parameters.ParapetHeightMm, 50);
            double firstFloorHeightMm = RoundToNearest(parameters.FirstFloorHeightMm, 50);
            double typicalFloorHeightMm = RoundToNearest(parameters.TypicalFloorHeightMm, 50);
            double typicalFloorSaleableAreaSqM = RoundToNearest(parameters.TypicalFloorSaleableAreaSqM, 50);
            double attachedCommercialAreaSqM = RoundToNearest(parameters.AttachedCommercialAreaSqM, 50);
            double builtInCommercialAreaSqM = RoundToNearest(parameters.BuiltInCommercialAreaSqM, 50);
            double totalBuildingAreaMeterSq = RoundToNearest(parameters.TotalBuildingAreaMeterSq, 50);

            //double totalHeightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);
            TransactionHelper.CreateTransaction(doc, "Обновить параметры семейства формы", () =>
            {
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.TotalFloorsParam, parameters.TotalFloorsCount, StorageType.Integer);
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.ParapetHeightParam, UnitManager.MmToFoot(parapetHeightMm), StorageType.Double);
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.FirstFloorHeightParam, UnitManager.MmToFoot(firstFloorHeightMm), StorageType.Double);
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.TypicalFloorHeightParam, UnitManager.MmToFoot(typicalFloorHeightMm), StorageType.Double);
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.TypicalFloorSaleableAreaParam, UnitManager.MeterSqToFootSq(typicalFloorSaleableAreaSqM), StorageType.Double);
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.AttachedCommercialAreaParam, UnitManager.MeterSqToFootSq(attachedCommercialAreaSqM), StorageType.Double);
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.BuiltInCommercialAreaParam, UnitManager.MeterSqToFootSq(builtInCommercialAreaSqM), StorageType.Double);
                ParameterHelper.SetParamValue(symbol!, ParameterConstants.TotalBuildingAreaParam, UnitManager.MeterSqToFootSq(totalBuildingAreaMeterSq), StorageType.Double);
            });
        }
    }

    private static double RoundToNearest(double value, double step)
    {
        if (step <= 0)
        {
            return value;
        }

        return Math.Round(value / step, MidpointRounding.AwayFromZero) * step;
    }

    private static void UpdateMassTypeName(FamilyInstance massInstance, View? view)
    {
        BoundingBoxXYZ? boundingBox = massInstance.get_BoundingBox(view);

        if (boundingBox is not null)
        {
            double sizeX = Math.Abs(boundingBox.Max.X - boundingBox.Min.X);
            double sizeY = Math.Abs(boundingBox.Max.Y - boundingBox.Min.Y);
            double sizeZ = Math.Abs(boundingBox.Max.Z - boundingBox.Min.Z);

            string familyName = massInstance.Symbol?.FamilyName ?? massInstance.Symbol?.Family?.Name ?? massInstance.Name;

            massInstance.SetTypeName(string.Format(CultureInfo.InvariantCulture, "{0} ({1}x{2}x{3})м", familyName, FormatSize(sizeX), FormatSize(sizeY), FormatSize(sizeZ)));
        }
    }

    private static string FormatSize(double length)
    {
        return UnitManager.FootToMt(length).ToString("0.###", CultureInfo.InvariantCulture);
    }

    private bool ShowParametersWindow(SiteLayoutParameters? parameters, FamilyInstance massInstance, bool isLocked, Action<SiteLayoutParameters>? onParametersChanged, out SiteLayoutParameters? result)
    {
        result = null;
        bool dialogResult = false;

        if (parameters is null)
        {
            throw new InvalidOperationException("Параметры не найдены");
        }

        SiteLayoutParametersWindow window = ServiceProviderHost.GetRequiredService<SiteLayoutParametersWindow>();

        window.ViewModel.LoadParameters(parameters);
        window.ViewModel.ParametersChangedCallback = p =>
        {
            onParametersChanged?.Invoke(p);
            UpdateSaleableDensityFromMass(window.ViewModel, massInstance);
        };
        window.ViewModel.IsLocked = isLocked;
        UpdateSaleableDensityFromMass(window.ViewModel, massInstance);

        if (true == window.ShowDialog())
        {
            result = window.ViewModel.GetParameters();
            dialogResult = result is not null;
        }

        return dialogResult;
    }

    private static void UpdateSaleableDensityFromMass(SiteLayoutParametersViewModel viewModel, FamilyInstance massInstance)
    {
        Parameter? densityParameter = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.SaleableDensityParam);

        ArgumentGuard.ThrowIfNull(densityParameter, $"Параметр '{ParameterConstants.SaleableDensityParam}' не найден.");

        if (densityParameter!.StorageType != StorageType.Double)
        {
            throw new InvalidOperationException($"Неверный тип {ParameterConstants.SaleableDensityParam}");
        }

        viewModel.SaleableDensity = densityParameter.AsDouble();
    }



}
