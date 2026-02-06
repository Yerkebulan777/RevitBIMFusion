using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using CommonUtils.Commands;
using CommonUtils.Guards;
using CommonUtils.Hosting;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit;
using RevitUtils.Helpers;
using SiteLayout.Helpers;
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
        SiteLayoutParameters? resultParameters = null;
        FamilyInstance? instanceMass = null;
        View? activeView = uidoc.ActiveView;
        Document? doc = uidoc.Document;
        message = string.Empty;

        ArgumentGuard.ThrowIfNull(doc, nameof(doc));
        ArgumentGuard.ThrowIfNull(uiapp, nameof(uiapp));
        ArgumentGuard.ThrowIfNull(activeView, nameof(activeView));

        try
        {
            Context.SuppressFailures();

            EnsureLandAreaGlobalParameter(doc);

            SiteLayoutSelectionFilter filter = new();

            const string sms = "Выберите линии границ здания или форму";

            Reference firstReference = uidoc.Selection.PickObject(ObjectType.Element, filter, sms);

            Element? firstElement = doc.GetElement(firstReference.ElementId);

            List<Reference> selectedReferences = [firstReference];

            if (firstElement is CurveElement)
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

                    if (ShowParametersWindow(existingParams, existingMass, (p) => ApplyParametersToMass(doc, existingMass, p), out resultParameters))
                    {
                        _logger.LogInformation("Mass updated. ID={MassId}", existingMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                        instanceMass = existingMass;
                    }
                }

                if (сurves is IList<Curve> curveList && curveList.Count > 3)
                {
                    SiteLayoutParameters? loadedParams = SettingsService.LoadLastParameters();

                    if (loadedParams is null)
                    {
                        _logger.LogWarning("Params load failed.");
                        throw new InvalidOperationException("Не удалось загрузить параметры.");
                    }

                    if (baseLevel is null)
                    {
                        _logger.LogError("Base level null.");
                        throw new InvalidOperationException("Базовый уровень не найден.");
                    }

                    _logger.LogInformation("Create mass: {CurveCount} curves, level '{LevelName}'", curveList.Count, baseLevel.Name);

                    // Логируем информацию о кривых для диагностики
                    for (int i = 0; i < curveList.Count; i++)
                    {
                        Curve curve = curveList[i];
                        _logger.LogDebug("Curve {Index}: {CurveType}, Bound={IsBound}, L={Length:F3}ft",
                            i, curve.GetType().Name, curve.IsBound, curve.Length);
                    }

                    try
                    {
                        // Сначала создаем массу с начальными параметрами
                        FamilyInstance? createdMass = _service.CreateMass(doc, curveList, loadedParams, baseLevel);

                        if (createdMass is null)
                        {
                            _logger.LogError("CreateMass null.");
                            throw new InvalidOperationException("Не удалось создать форму. Проверьте, что линии образуют замкнутый контур.");
                        }

                        _logger.LogInformation("Mass created. ID={MassId}, Type={TypeName}",
                            createdMass.Id, createdMass.Symbol?.Name ?? "Unknown");

                        // Показываем окно с callback для мгновенного обновления
                        if (ShowParametersWindow(loadedParams, createdMass, (p) => ApplyParametersToMass(doc, createdMass, p), out resultParameters))
                        {
                            SettingsService.SaveParameters(resultParameters!);
                            instanceMass = createdMass;
                        }
                    }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
                    {
                        _logger.LogError(ex, "Extrude failed. Curves invalid.");
                        throw new InvalidOperationException("Не удалось создать выдавливание. Убедитесь, что линии образуют замкнутый контур и не пересекаются.", ex);
                    }
                }

                /// Обновление параметров площади и привязка глобального параметра
                if (instanceMass is not null && resultParameters is not null)
                {
                    try
                    {
                        double areaInSqFt = CalculateMassArea(instanceMass);
                        _logger.LogDebug("Mass area: {AreaSqFt:F2}ft²", areaInSqFt);

                        double footprintArea = RoundToNearest(UnitManager.FootSqToMeterSq(areaInSqFt), 50);
                        _logger.LogInformation("Footprint: {Area}m² (from {OriginalArea:F2}m²)",
                            footprintArea, UnitManager.FootSqToMeterSq(areaInSqFt));

                        MassHelper.CreateMassFloorOnBaseLevel(doc, instanceMass, baseLevel);
                        resultParameters.TotalBuildingAreaMeterSq = footprintArea;
                        BindLandAreaGlobalParameter(doc, instanceMass);
                        UpdateMassTypeName(instanceMass, activeView);

                        _logger.LogInformation("Mass params updated.");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Update/bind failed: {ErrorMessage}", ex.Message);
                        throw;
                    }
                }

                return Result.Succeeded;
            }

            _logger.LogWarning("Invalid selection: {SelectionMessage}", message);
            return Result.Cancelled;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            message = "Отменено пользователем.";
            _logger.LogInformation("Selection canceled.");
            return Result.Cancelled;
        }
        catch (InvalidOperationException ex)
        {
            message = ex.Message;
            _logger.LogWarning(ex, "SiteLayout invalid input: {ErrorMessage}", ex.Message);
            TaskDialog.Show("SiteLayout", message);
            return Result.Cancelled;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            message = "Ошибка Revit API: " + ex.Message;
            _logger.LogError(ex, "Revit InvalidOperation: {ErrorMessage}", ex.Message);
            TaskDialog.Show("SiteLayout - Ошибка геометрии", message);
            return Result.Failed;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException ex)
        {
            message = "Недопустимые параметры: " + ex.Message;
            _logger.LogError(ex, "Revit Argument: {ErrorMessage}", ex.Message);
            TaskDialog.Show("SiteLayout - Ошибка параметров", message);
            return Result.Failed;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            _logger.LogError(ex, "Unhandled: {ErrorType} - {ErrorMessage}",
                ex.GetType().Name, ex.Message);
            TaskDialog.Show("SiteLayout - Непредвиденная ошибка", $"{ex.GetType().Name}: {message}");
            return Result.Failed;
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
                _logger.LogInformation("Selected mass: {MassId}", mass!.Id);
                message = string.Empty;
                return true;
            case >= 3 when TryGetSelectedCurves(uiDoc, selectedIds, out сurves):
                _logger.LogInformation("Selected curves: {CurveCount}", сurves!.Count);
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

    private bool TryGetSelectedCurves(UIDocument uiDoc, ICollection<ElementId> selectedIds, out IList<Curve>? curves)
    {
        curves = [];

        foreach (ElementId elementId in selectedIds.Cast<ElementId>())
        {
            Element? element = uiDoc.Document.GetElement(elementId);

            if (element is ModelCurve modelCurve)
            {
                Curve? geomCurve = modelCurve.GeometryCurve;
                if (geomCurve is not null)
                {
                    curves.Add(geomCurve);
                    _logger.LogDebug("Add ModelCurve: {ElementId}, {CurveType}, L={Length:F3}ft",
                        elementId, geomCurve.GetType().Name, geomCurve.Length);
                }
            }
            else if (element is CurveElement curveElement)
            {
                Curve? geomCurve = curveElement.GeometryCurve;
                if (geomCurve is not null)
                {
                    curves.Add(geomCurve);
                    _logger.LogDebug("Add CurveElem: {ElementId}, {CurveType}, L={Length:F3}ft",
                        elementId, geomCurve.GetType().Name, geomCurve.Length);
                }
            }
        }

        bool hasEnoughCurves = curves.Count > 3;
        _logger.LogInformation("Curves: {CurveCount}/{SelectedCount}, ok={IsValid}",
            curves.Count, selectedIds.Count, hasEnoughCurves);

        return hasEnoughCurves;
    }

    private static bool TryGetMassInstance(Element element, out FamilyInstance? massInstance)
    {
        return MassCategoryHelper.IsMassInstance(element, out massInstance);
    }

    private double CalculateMassArea(FamilyInstance massInstance)
    {
        double maxAreaSqFt = 0.0;

        Options options = new()
        {
            ComputeReferences = false,
            DetailLevel = ViewDetailLevel.Fine
        };

        GeometryElement? geometry = massInstance.get_Geometry(options);

        if (geometry is null)
        {
            _logger.LogWarning("Mass {MassId} geometry null", massInstance.Id);
            return maxAreaSqFt;
        }

        if (!geometry.IsElementGeometry)
        {
            _logger.LogWarning("Mass {MassId} non-element geometry", massInstance.Id);
            return maxAreaSqFt;
        }

        int geometryObjectCount = 0;
        foreach (GeometryObject geometryObject in geometry)
        {
            geometryObjectCount++;
            double areaBefore = maxAreaSqFt;
            GeometryHelper.GetHorizontalFaceArea(geometryObject, ref maxAreaSqFt);

            if (maxAreaSqFt > areaBefore)
            {
                _logger.LogDebug("Max area {NewArea:F2}ft² (was {OldArea:F2}) in {GeomType}",
                    maxAreaSqFt, areaBefore, geometryObject.GetType().Name);
            }
        }

        _logger.LogDebug("Geom objs: {GeometryObjectCount}, max area {MaxArea:F2}ft²",
            geometryObjectCount, maxAreaSqFt);

        return maxAreaSqFt;
    }

    private void EnsureLandAreaGlobalParameter(Document doc)
    {
        GlobalParameter? globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, ParameterConstants.LandAreaParameterName, SpecTypeId.Area);

        _logger.LogDebug("Global param ok: '{ParameterName}'", globalParameter?.Name);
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
                _logger.LogInformation("Bind global '{GlobalParam}' -> '{FamilyParam}'", ParameterConstants.LandAreaParameterName, ParameterConstants.SiteAreaParameterName);
            }
            else
            {
                _logger.LogWarning("Bind failed '{GlobalParam}' -> '{FamilyParam}'", ParameterConstants.LandAreaParameterName, ParameterConstants.SiteAreaParameterName);
            }
        });
    }

    private static SiteLayoutParameters? GetParametersFromMass(FamilyInstance massInstance)
    {
        Dictionary<string, Parameter> parameters = GetRequiredParameters(
            massInstance,
            ParameterConstants.SiteAreaParameterName,
            ParameterConstants.ParapetHeightParam,
            ParameterConstants.TotalFloorsParam,
            ParameterConstants.FirstFloorHeightParam,
            ParameterConstants.TotalBuildingAreaParam,
            ParameterConstants.TypicalFloorHeightParam,
            ParameterConstants.BuiltInCommercialAreaParam,
            ParameterConstants.AttachedCommercialAreaParam,
            ParameterConstants.TypicalFloorSaleableAreaParam);

        return new SiteLayoutParameters
        {
            TotalFloorsCount = parameters[ParameterConstants.TotalFloorsParam].AsInteger(),
            ParapetHeightMm = UnitManager.FootToMm(parameters[ParameterConstants.ParapetHeightParam].AsDouble()),
            FirstFloorHeightMm = UnitManager.FootToMm(parameters[ParameterConstants.FirstFloorHeightParam].AsDouble()),
            TypicalFloorHeightMm = UnitManager.FootToMm(parameters[ParameterConstants.TypicalFloorHeightParam].AsDouble()),
            TotalBuildingAreaMeterSq = UnitManager.FootSqToMeterSq(parameters[ParameterConstants.TotalBuildingAreaParam].AsDouble()),
            BuiltInCommercialAreaSqM = UnitManager.FootSqToMeterSq(parameters[ParameterConstants.BuiltInCommercialAreaParam].AsDouble()),
            AttachedCommercialAreaSqM = UnitManager.FootSqToMeterSq(parameters[ParameterConstants.AttachedCommercialAreaParam].AsDouble()),
            TypicalFloorSaleableAreaSqM = UnitManager.FootSqToMeterSq(parameters[ParameterConstants.TypicalFloorSaleableAreaParam].AsDouble()),
        };
    }

    private static Dictionary<string, Parameter> GetRequiredParameters(FamilyInstance massInstance, params string[] paramNames)
    {
        Dictionary<string, Parameter> result = new Dictionary<string, Parameter>(paramNames.Length);

        foreach (string paramName in paramNames)
        {
            Parameter? parameter = ParameterHelper.GetInstanceOrTypeParameter(massInstance, paramName);

            if (parameter is null)
            {
                throw new InvalidOperationException($"Параметр '{paramName}' не найден.");
            }

            result[paramName] = parameter;
        }

        return result;
    }

    private static void ApplyParametersToMass(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        FamilySymbol? symbol = massInstance.Symbol;

        if (symbol is not null)
        {
            double parapetHeightMm = RoundToNearest(parameters.ParapetHeightMm, 50);
            double firstFloorHeightMm = RoundToNearest(parameters.FirstFloorHeightMm, 50);
            double typicalFloorHeightMm = RoundToNearest(parameters.TypicalFloorHeightMm, 50);
            double totalBuildingAreaMeterSq = RoundToNearest(parameters.TotalBuildingAreaMeterSq, 5);
            double builtInCommercialAreaSqM = RoundToNearest(parameters.BuiltInCommercialAreaSqM, 5);
            double attachedCommercialAreaSqM = RoundToNearest(parameters.AttachedCommercialAreaSqM, 5);
            double typicalFloorSaleableAreaSqM = RoundToNearest(parameters.TypicalFloorSaleableAreaSqM, 5);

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

    private static double RoundToNearest(double value, double increment)
    {
        return Math.Round(value / increment, MidpointRounding.AwayFromZero) * increment;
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

    private bool ShowParametersWindow(SiteLayoutParameters? parameters, FamilyInstance massInstance, Action<SiteLayoutParameters>? onParametersChanged, out SiteLayoutParameters? result)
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
        
        UpdateSaleableDensityFromMass(window.ViewModel, massInstance);

        if (true == window.ShowDialog())
        {
            result = window.ViewModel.GetParameters();
            window.ViewModel.IsLocked = false;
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
