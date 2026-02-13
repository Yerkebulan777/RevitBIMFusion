using Autodesk.Revit.ApplicationServices;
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

public sealed class SiteLayoutHandler(
    ILogger<SiteLayoutHandler> logger,
    MassCreationService massService,
    SettingsService settingsService) : ICommandHandler
{
    private readonly ILogger<SiteLayoutHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly MassCreationService _service = massService ?? throw new ArgumentNullException(nameof(massService));
    private readonly SettingsService _settings = settingsService ?? throw new ArgumentNullException(nameof(settingsService));

    public Result Execute(CommandContext context, out string message)
    {
        UIDocument uidoc = CommandContext.UiApplication.ActiveUIDocument;
        UIApplication uiapp = CommandContext.UiApplication;
        View? activeView = uidoc.ActiveView;
        Document? doc = uidoc.Document;
        message = string.Empty;

        ArgumentGuard.ThrowIfNull(doc, nameof(doc));
        ArgumentGuard.ThrowIfNull(uiapp, nameof(uiapp));
        ArgumentGuard.ThrowIfNull(activeView, nameof(activeView));

        try
        {
            Context.SuppressFailures(true);
            EnsureLandAreaGlobalParameter(doc);
            EnsureProjectSharedParameters(doc);

            Level baseLevel = LevelHelper.GetBaseLevel(doc);
            _logger.LogDebug("Base level: '{Level}' (elevation {Elevation:F2}ft)", baseLevel.Name, baseLevel.Elevation);

            SiteLayoutParameters? resultParameters = null;
            FamilyInstance? instanceMass = null;

            while (true)
            {
                ICollection<ElementId> selectedIds = SelectBoundaryElements(uidoc);

                if (selectedIds.Count == 0)
                {
                    message = "Не выбрано!";
                    _logger.LogWarning("No elements selected, cancelling");
                    return Result.Cancelled;
                }

                if (!TryGetSelection(uidoc, selectedIds, out FamilyInstance? selectedMass, out IList<Curve>? curves, out message))
                {
                    _logger.LogWarning("Invalid selection ({Count} elements): {Message}", selectedIds.Count, message);
                    return Result.Cancelled;
                }

                if (selectedMass is not null)
                {
                    if (IsMassCreatedFromLines(selectedMass))
                    {
                        DeleteMass(doc, selectedMass);
                        continue;
                    }

                    (instanceMass, resultParameters) = UpdateExistingMass(doc, selectedMass);
                }
                else if (curves is { Count: > 3 })
                {
                    (instanceMass, resultParameters) = CreateMassFromCurves(doc, curves, baseLevel);
                }

                break;
            }

            if (instanceMass is not null && resultParameters is not null)
            {
                FinalizeAndBindMass(doc, instanceMass, resultParameters, baseLevel, activeView);
            }
            else
            {
                _logger.LogInformation("No mass finalized (dialog cancelled or no valid selection)");
            }

            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            message = "Отменено пользователем.";
            _logger.LogInformation("Canceled by user");
            return Result.Cancelled;
        }
        catch (Exception ex) when (ex is not Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            _logger.LogError(ex, "SiteLayout command failed");
            throw;
        }
        finally
        {
            Context.RestoreFailures();
            MassVisibilityHelper.EnableMassVisibility(activeView);
            MassVisibilityHelper.PressShowMassButton(uiapp);
        }
    }

    private static ICollection<ElementId> SelectBoundaryElements(UIDocument uidoc)
    {
        SiteLayoutSelectionFilter filter = new();
        const string sms = "Выберите линии границ здания или форму";

        Reference firstReference = uidoc.Selection.PickObject(ObjectType.Element, filter, sms);
        Element? firstElement = uidoc.Document.GetElement(firstReference.ElementId);

        List<Reference> selectedReferences = [firstReference];

        if (firstElement is CurveElement)
        {
            const string additionalSms = "Выберите остальные линии границ здания";
            IList<Reference> additionalReferences = uidoc.Selection.PickObjects(ObjectType.Element, filter, additionalSms);
            selectedReferences.AddRange(additionalReferences);
        }

        return new HashSet<ElementId>(selectedReferences.Select(r => r.ElementId));
    }

    private (FamilyInstance? mass, SiteLayoutParameters? parameters) UpdateExistingMass(Document doc, FamilyInstance existingMass)
    {
        EnsureFamilyParameters(doc, existingMass);
        SiteLayoutParameters? existingParams = GetParametersFromMass(existingMass);

        if (ShowParametersWindow(existingParams, existingMass, p => ApplyParametersToMass(doc, existingMass, p), out SiteLayoutParameters? resultParameters))
        {
            _logger.LogInformation("Updated mass #{Id}", existingMass.Id);
            _settings.SaveParameters(resultParameters!);
            return (existingMass, resultParameters);
        }

        return (null, null);
    }

    private void EnsureFamilyParameters(Document doc, FamilyInstance massInstance)
    {
        FamilySymbol? symbol = massInstance.Symbol;
        if (symbol is null)
        {
            _logger.LogWarning("Mass #{Id}: symbol is null, cannot ensure parameters", massInstance.Id);
            return;
        }

        Family family = symbol.Family;
        if (!family.IsEditable || family.IsInPlace)
        {
            _logger.LogDebug("Family '{Name}': skipping (IsEditable={IsEditable}, IsInPlace={IsInPlace})",
                family.Name, family.IsEditable, family.IsInPlace);
            return;
        }

        Document familyDoc;
        try
        {
            familyDoc = doc.EditFamily(family);
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            _logger.LogWarning("Skip parameters for family '{Name}': {Message}", family.Name, ex.Message);
            return;
        }

        if (familyDoc is null)
        {
            _logger.LogWarning("Family '{Name}': EditFamily returned null", family.Name);
            return;
        }

        if (!familyDoc.IsFamilyDocument)
        {
            _logger.LogWarning("Edited family document '{Name}' is not a family document.", family.Name);
            familyDoc.Close(false);
            return;
        }

        bool familyModified = false;

        try
        {
            using (Transaction t = new(familyDoc, "Add Parameters"))
            {
                t.Start();

                foreach (var descriptor in ParameterConstants.ProjectSharedParameters)
                {
                    try
                    {
                        SharedParameterHelper.AddSharedParameterToFamily(familyDoc, doc.Application, descriptor);
                        familyModified = true;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning("Failed to add shared param '{Name}': {Message}", descriptor.Name, ex.Message);
                    }
                }

                try
                {
                    FamilyManager fm = familyDoc.FamilyManager;

                    if (fm.get_Parameter(ParameterConstants.TotalFloorsParam) is null)
                    {
                        FamilyParameter p = FamilyHelper.CreateParameter(fm, ParameterConstants.TotalFloorsParam, SpecTypeId.Number, GroupTypeId.Data, false, null);
                        if (fm.CurrentType is null) fm.NewType("Default");
                        try { fm.Set(p, 1); } catch { }
                        familyModified = true;
                    }

                    if (fm.get_Parameter(ParameterConstants.ParapetHeightParam) is null)
                    {
                        FamilyHelper.CreateParameter(fm, ParameterConstants.ParapetHeightParam, SpecTypeId.Length, GroupTypeId.Data, false, UnitManager.MmToFoot(1000));
                        familyModified = true;
                    }

                    if (fm.get_Parameter(ParameterConstants.FirstFloorHeightParam) is null)
                    {
                        FamilyHelper.CreateParameter(fm, ParameterConstants.FirstFloorHeightParam, SpecTypeId.Length, GroupTypeId.Data, false, UnitManager.MmToFoot(3500));
                        familyModified = true;
                    }

                    if (fm.get_Parameter(ParameterConstants.TypicalFloorHeightParam) is null)
                    {
                        FamilyHelper.CreateParameter(fm, ParameterConstants.TypicalFloorHeightParam, SpecTypeId.Length, GroupTypeId.Data, false, UnitManager.MmToFoot(3000));
                        familyModified = true;
                    }

                    if (fm.get_Parameter(ParameterConstants.TypicalFloorSaleableAreaParam) is null)
                    {
                        FamilyHelper.CreateParameter(fm, ParameterConstants.TypicalFloorSaleableAreaParam, SpecTypeId.Area, GroupTypeId.AnalysisResults, false, 0);
                        familyModified = true;
                    }

                    if (fm.get_Parameter(ParameterConstants.SaleableBuiltInCommercialAreaParam) is null)
                    {
                        FamilyHelper.CreateParameter(fm, ParameterConstants.SaleableBuiltInCommercialAreaParam, SpecTypeId.Area, GroupTypeId.AnalysisResults, false, 0);
                        familyModified = true;
                    }

                    if (fm.get_Parameter(ParameterConstants.SaleableAttachedCommercialAreaParam) is null)
                    {
                        FamilyHelper.CreateParameter(fm, ParameterConstants.SaleableAttachedCommercialAreaParam, SpecTypeId.Area, GroupTypeId.AnalysisResults, false, 0);
                        familyModified = true;
                    }

                    if (fm.get_Parameter(ParameterConstants.SiteAreaParameterName) is null)
                    {
                        FamilyHelper.CreateParameter(fm, ParameterConstants.SiteAreaParameterName, SpecTypeId.Area, GroupTypeId.Data, true, 0);
                        familyModified = true;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("Failed to add input params: {Message}", ex.Message);
                }

                if (familyModified)
                {
                    t.Commit();
                }
                else
                {
                    t.RollBack();
                }
            }

            if (familyModified)
            {
                familyDoc.LoadFamily(doc, new FamilyLoadOptions());
            }
        }
        finally
        {
            familyDoc.Close(false);
        }
    }

    private (FamilyInstance? mass, SiteLayoutParameters? parameters) CreateMassFromCurves(Document doc, IList<Curve> curveList, Level baseLevel)
    {
        SiteLayoutParameters? loadedParams = _settings.LoadLastParameters();

        ArgumentGuard.ThrowIfNull(loadedParams, nameof(loadedParams));
        ArgumentGuard.ThrowIfNull(baseLevel, nameof(baseLevel.Name));

        _logger.LogInformation("Creating mass: {Count} curves, level '{Level}'", curveList.Count, baseLevel.Name);

        FamilyInstance? createdMass = _service.CreateMass(doc, curveList, loadedParams, baseLevel);

        if (createdMass is null)
        {
            _logger.LogError("Failed to create mass from {Count} curves on level '{Level}'", curveList.Count, baseLevel.Name);
            throw new InvalidOperationException("Не удалось создать форму. Проверьте, что линии образуют замкнутый контур.");
        }

        _logger.LogInformation("Created mass #{Id}", createdMass.Id);

        EnsureFamilyParameters(doc, createdMass);
        loadedParams.IsCreatedFromLines = true;

        if (ShowParametersWindow(loadedParams, createdMass, p => ApplyParametersToMass(doc, createdMass, p), out SiteLayoutParameters? resultParameters))
        {
            _settings.SaveParameters(resultParameters!);
            return (createdMass, resultParameters);
        }

        return (null, null);
    }

    private void FinalizeAndBindMass(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters, Level baseLevel, View? view)
    {
        double areaInSqFt = CalculateMassArea(massInstance);
        double footprintAreaSqM = UnitManager.FootSqToMeterSq(areaInSqFt);
        _logger.LogInformation("Footprint area: {Area}m²", footprintAreaSqM);

        double totalBuildingAreaSqM = footprintAreaSqM * parameters.TotalFloorsCount;
        _logger.LogInformation("Total building area: {Area}m² ({Footprint}m² × {Floors})",
            totalBuildingAreaSqM, footprintAreaSqM, parameters.TotalFloorsCount);

        double volumeInCuFt = CalculateMassVolume(massInstance);
        double volumeM3 = Math.Round(UnitManager.CubicFootToCubicMeter(volumeInCuFt), 2);
        _logger.LogInformation("Volume: {Volume}m³", volumeM3);

        MassHelper.CreateMassFloorOnBaseLevel(doc, massInstance, baseLevel);
        parameters.FootprintAreaMeterSq = footprintAreaSqM;
        BindLandAreaGlobalParameter(doc, massInstance);
        UpdateMassTypeName(massInstance, view);

        TransactionHelper.CreateTransaction(doc, "Обновить площади", () =>
        {
            FamilySymbol? symbol = massInstance.Symbol;
            if (symbol is null) return;

            ParameterHelper.SetParamValue(symbol, ParameterConstants.FootprintAreaParam,
                UnitManager.MeterSqToFootSq(footprintAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(massInstance, ParameterConstants.FootprintAreaParam,
                UnitManager.MeterSqToFootSq(footprintAreaSqM), StorageType.Double);

            ParameterHelper.SetParamValue(symbol, ParameterConstants.TotalBuildingAreaParam,
                UnitManager.MeterSqToFootSq(totalBuildingAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(massInstance, ParameterConstants.TotalBuildingAreaParam,
                UnitManager.MeterSqToFootSq(totalBuildingAreaSqM), StorageType.Double);

            doc.Regenerate();
        });

        SetProjectSharedParameterValues(doc, massInstance, parameters, volumeInCuFt);
    }

    private void SetProjectSharedParameterValues(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters, double volumeInCuFt)
    {
        FamilySymbol? symbol = massInstance.Symbol;

        if (symbol is null)
        {
            _logger.LogWarning("Mass #{Id}: symbol is null, cannot set shared parameters", massInstance.Id);
            return;
        }

        double saleableApartmentAreaSqM = parameters.TypicalFloorSaleableAreaSqM * (parameters.TotalFloorsCount - 1);
        double saleableBuiltInCommercialAreaSqM = parameters.SaleableBuiltInCommercialAreaSqM;
        double saleableAttachedCommercialAreaSqM = parameters.SaleableAttachedCommercialAreaSqM;
        double saleableCommercialAreaSqM = parameters.SaleableCommercialAreaSqM;

        TransactionHelper.CreateTransaction(doc, "Обновить общие параметры проекта", () =>
        {
            ParameterHelper.SetParamValue(symbol, ParameterConstants.BuildingVolumeParam,
                volumeInCuFt, StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.SaleableApartmentAreaParam,
                UnitManager.MeterSqToFootSq(saleableApartmentAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.SaleableBuiltInCommercialAreaParam,
                UnitManager.MeterSqToFootSq(saleableBuiltInCommercialAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.SaleableAttachedCommercialAreaParam,
                UnitManager.MeterSqToFootSq(saleableAttachedCommercialAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.SaleableCommercialAreaParam,
                UnitManager.MeterSqToFootSq(saleableCommercialAreaSqM), StorageType.Double);
            doc.Regenerate();
        });

        _logger.LogInformation(
            "Shared params set: Volume={Volume}cuft, AptArea={AptArea}m², BuiltInComArea={BuiltInComArea}m², AttachedComArea={AttachedComArea}m², ComArea={ComArea}m²",
            volumeInCuFt, saleableApartmentAreaSqM, saleableBuiltInCommercialAreaSqM, saleableAttachedCommercialAreaSqM, saleableCommercialAreaSqM);
    }

    private bool TryGetSelection(UIDocument uiDoc, ICollection<ElementId> selectedIds, out FamilyInstance? mass, out IList<Curve>? curves, out string message)
    {
        mass = null;
        curves = null;
        message = "Выберите одну форму или замкнутые линии границ здания.";

        switch (selectedIds.Count)
        {
            case 1 when TryGetSelectedMass(uiDoc, selectedIds, out mass):
                _logger.LogDebug("Selected mass #{Id}", mass!.Id);
                message = string.Empty;
                return true;
            case >= 3 when TryGetSelectedCurves(uiDoc, selectedIds, out curves):
                _logger.LogDebug("Selected {Count} curves", curves!.Count);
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
        return element is not null && MassCategoryHelper.IsMassInstance(element, out massInstance);
    }

    private bool TryGetSelectedCurves(UIDocument uiDoc, ICollection<ElementId> selectedIds, out IList<Curve>? curves)
    {
        curves = [];
        int skippedCount = 0;

        foreach (ElementId elementId in selectedIds)
        {
            Element? element = uiDoc.Document.GetElement(elementId);

            Curve? geomCurve = element switch
            {
                ModelCurve modelCurve => modelCurve.GeometryCurve,
                CurveElement curveElement => curveElement.GeometryCurve,
                _ => null
            };

            if (geomCurve is not null)
            {
                curves.Add(geomCurve);
            }
            else
            {
                skippedCount++;
                _logger.LogDebug("Skipped element #{Id} ({Type}): not a curve", elementId, element?.GetType().Name ?? "null");
            }
        }

        if (skippedCount > 0)
        {
            _logger.LogWarning("Skipped {SkippedCount} of {TotalCount} selected elements (not curves)", skippedCount, selectedIds.Count);
        }

        return curves.Count > 3;
    }

    private static bool IsMassCreatedFromLines(FamilyInstance mass)
    {
        Parameter? param = ParameterHelper.GetInstanceOrTypeParameter(mass, ParameterConstants.CreatedFromLinesParam);
        return param is not null && param.AsInteger() == 1;
    }

    private void DeleteMass(Document doc, FamilyInstance mass)
    {
        TransactionHelper.CreateTransaction(doc, "Удалить форму", () =>
        {
            doc.Delete(mass.Id);
        });

        _logger.LogInformation("Deleted auto-created mass #{Id}", mass.Id);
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
            _logger.LogWarning("Mass #{Id}: invalid geometry", massInstance.Id);
            return maxAreaSqFt;
        }

        foreach (GeometryObject geometryObject in geometry)
        {
            GeometryHelper.GetMaxHorizontalDownFaceArea(geometryObject, ref maxAreaSqFt);
        }

        return maxAreaSqFt;
    }

    private double CalculateMassVolume(FamilyInstance massInstance)
    {
        double totalVolumeCuFt = 0.0;

        Options options = new()
        {
            ComputeReferences = false,
            DetailLevel = ViewDetailLevel.Fine
        };

        GeometryElement? geometry = massInstance.get_Geometry(options);

        if (geometry is null)
        {
            _logger.LogWarning("Mass #{Id}: invalid geometry for volume", massInstance.Id);
            return totalVolumeCuFt;
        }

        foreach (GeometryObject geometryObject in geometry)
        {
            totalVolumeCuFt += GeometryHelper.GetSolidVolume(geometryObject);
        }

        return totalVolumeCuFt;
    }

    private void EnsureLandAreaGlobalParameter(Document doc)
    {
        GlobalParameterHelper.GetOrCreateGlobalParameter(doc, ParameterConstants.SiteAreaParameterName, SpecTypeId.Area);
    }

    private static void EnsureProjectSharedParameters(Document doc)
    {
        Application app = CommandContext.UiApplication.Application;

        TransactionHelper.CreateTransaction(doc, "Создать общие параметры проекта", () =>
        {
            SharedParameterHelper.EnsureProjectSharedParameters(doc, app, ParameterConstants.ProjectSharedParameters);
        });
    }

    private void BindLandAreaGlobalParameter(Document doc, FamilyInstance massInstance)
    {
        Parameter? landAreaParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.SiteAreaParameterName);
        GlobalParameter? globalParam = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, ParameterConstants.SiteAreaParameterName, SpecTypeId.Area);

        ArgumentGuard.ThrowIfNull(landAreaParam, $"Параметр '{ParameterConstants.SiteAreaParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(globalParam, $"Глобальный параметр '{ParameterConstants.SiteAreaParameterName}' не найден.");

        TransactionHelper.CreateTransaction(doc, "Связь глобального параметра", () =>
        {
            bool success = GlobalParameterHelper.AssociateParameterWithGlobal(landAreaParam!, globalParam!.Id);

            if (success)
            {
                _logger.LogDebug("Bound global parameter '{ParamName}' to mass #{Id}", ParameterConstants.SiteAreaParameterName, massInstance.Id);
            }
            else
            {
                _logger.LogWarning("Failed to bind global parameter '{ParamName}' to mass #{Id}", ParameterConstants.SiteAreaParameterName, massInstance.Id);
            }
        });
    }

    private SiteLayoutParameters? GetParametersFromMass(FamilyInstance massInstance)
    {
        Dictionary<string, Parameter> parameters = GetRequiredParameters(
            massInstance,
            ParameterConstants.SiteAreaParameterName,
            ParameterConstants.ParapetHeightParam,
            ParameterConstants.TotalFloorsParam,
            ParameterConstants.FirstFloorHeightParam,
            ParameterConstants.TypicalFloorHeightParam,
            ParameterConstants.SaleableBuiltInCommercialAreaParam,
            ParameterConstants.SaleableAttachedCommercialAreaParam,
            ParameterConstants.TypicalFloorSaleableAreaParam);

        // Площадь застройки: читаем новый параметр, если нет — fallback на старый TotalBuildingArea
        Parameter? footprintParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.FootprintAreaParam);
        double footprintAreaSqM;

        if (footprintParam is not null && footprintParam.AsDouble() > 0)
        {
            footprintAreaSqM = UnitManager.FootSqToMeterSq(footprintParam.AsDouble());
        }
        else
        {
            Parameter? legacyAreaParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TotalBuildingAreaParam);
            footprintAreaSqM = legacyAreaParam is not null
                ? UnitManager.FootSqToMeterSq(legacyAreaParam.AsDouble())
                : 0.0;
            _logger.LogDebug("Mass #{Id}: FootprintAreaParam not found, using legacy TotalBuildingAreaParam as footprint", massInstance.Id);
        }

        Parameter? createdFromLinesParam = ParameterHelper.GetInstanceOrTypeParameter(
            massInstance, ParameterConstants.CreatedFromLinesParam);

        return new SiteLayoutParameters
        {
            TotalFloorsCount = parameters[ParameterConstants.TotalFloorsParam].AsInteger(),
            ParapetHeightMm = UnitManager.FootToMm(parameters[ParameterConstants.ParapetHeightParam].AsDouble()),
            FirstFloorHeightMm = UnitManager.FootToMm(parameters[ParameterConstants.FirstFloorHeightParam].AsDouble()),
            TypicalFloorHeightMm = UnitManager.FootToMm(parameters[ParameterConstants.TypicalFloorHeightParam].AsDouble()),
            FootprintAreaMeterSq = footprintAreaSqM,
            SaleableBuiltInCommercialAreaSqM = UnitManager.FootSqToMeterSq(parameters[ParameterConstants.SaleableBuiltInCommercialAreaParam].AsDouble()),
            SaleableAttachedCommercialAreaSqM = UnitManager.FootSqToMeterSq(parameters[ParameterConstants.SaleableAttachedCommercialAreaParam].AsDouble()),
            TypicalFloorSaleableAreaSqM = UnitManager.FootSqToMeterSq(parameters[ParameterConstants.TypicalFloorSaleableAreaParam].AsDouble()),
            IsCreatedFromLines = createdFromLinesParam is not null && createdFromLinesParam.AsInteger() == 1,
        };
    }

    private Dictionary<string, Parameter> GetRequiredParameters(FamilyInstance massInstance, params string[] paramNames)
    {
        Dictionary<string, Parameter> result = new(paramNames.Length);

        foreach (string paramName in paramNames)
        {
            Parameter? parameter = ParameterHelper.GetInstanceOrTypeParameter(massInstance, paramName);

            if (parameter is null)
            {
                _logger.LogError("Mass #{Id}: required parameter '{ParamName}' not found", massInstance.Id, paramName);
                throw new InvalidOperationException($"Параметр '{paramName}' не найден в массе #{massInstance.Id}.");
            }

            result[paramName] = parameter;
        }

        return result;
    }

    private void ApplyParametersToMass(Document doc, FamilyInstance massInstance, SiteLayoutParameters parameters)
    {
        FamilySymbol? symbol = massInstance.Symbol;

        if (symbol is null)
        {
            _logger.LogWarning("Mass #{Id}: symbol is null, cannot apply parameters", massInstance.Id);
            return;
        }

        double parapetHeightMm = parameters.ParapetHeightMm;
        double firstFloorHeightMm = parameters.FirstFloorHeightMm;
        double typicalFloorHeightMm = parameters.TypicalFloorHeightMm;
        double footprintAreaMeterSq = parameters.FootprintAreaMeterSq;
        double totalBuildingAreaMeterSq = parameters.TotalBuildingAreaMeterSq;
        double saleableBuiltInCommercialAreaSqM = parameters.SaleableBuiltInCommercialAreaSqM;
        double saleableAttachedCommercialAreaSqM = parameters.SaleableAttachedCommercialAreaSqM;
        double typicalFloorSaleableAreaSqM = parameters.TypicalFloorSaleableAreaSqM;

        TransactionHelper.CreateTransaction(doc, "Обновить параметры семейства формы", () =>
        {
            ParameterHelper.SetParamValue(symbol, ParameterConstants.TotalFloorsParam, parameters.TotalFloorsCount, StorageType.Integer);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.ParapetHeightParam, UnitManager.MmToFoot(parapetHeightMm), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.FirstFloorHeightParam, UnitManager.MmToFoot(firstFloorHeightMm), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.TypicalFloorHeightParam, UnitManager.MmToFoot(typicalFloorHeightMm), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.TypicalFloorSaleableAreaParam, UnitManager.MeterSqToFootSq(typicalFloorSaleableAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.SaleableBuiltInCommercialAreaParam, UnitManager.MeterSqToFootSq(saleableBuiltInCommercialAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.SaleableAttachedCommercialAreaParam, UnitManager.MeterSqToFootSq(saleableAttachedCommercialAreaSqM), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.FootprintAreaParam, UnitManager.MeterSqToFootSq(footprintAreaMeterSq), StorageType.Double);
            ParameterHelper.SetParamValue(symbol, ParameterConstants.TotalBuildingAreaParam, UnitManager.MeterSqToFootSq(totalBuildingAreaMeterSq), StorageType.Double);
            doc.Regenerate();
        });
    }

    private static void UpdateMassTypeName(FamilyInstance massInstance, View? view)
    {
        BoundingBoxXYZ? boundingBox = massInstance.get_BoundingBox(view);

        if (boundingBox is null)
        {
            return;
        }

        double sizeX = Math.Abs(boundingBox.Max.X - boundingBox.Min.X);
        double sizeY = Math.Abs(boundingBox.Max.Y - boundingBox.Min.Y);
        double sizeZ = Math.Abs(boundingBox.Max.Z - boundingBox.Min.Z);

        string familyName = massInstance.Symbol?.FamilyName ?? massInstance.Symbol?.Family?.Name ?? massInstance.Name;

        massInstance.SetTypeName(string.Format(CultureInfo.InvariantCulture, "{0} ({1}x{2}x{3})", familyName, FormatSize(sizeX), FormatSize(sizeY), FormatSize(sizeZ)));
    }

    private static string FormatSize(double length)
    {
        double roundedMeters = UnitManager.FootToMt(length, 1);
        return roundedMeters.ToString("0.0", CultureInfo.InvariantCulture);
    }

    private bool ShowParametersWindow(SiteLayoutParameters? parameters, FamilyInstance massInstance, Action<SiteLayoutParameters>? onParametersChanged, out SiteLayoutParameters? result)
    {
        result = null;

        if (parameters is null)
        {
            _logger.LogError("Mass #{Id}: parameters object is null, cannot show window", massInstance.Id);
            throw new InvalidOperationException("Параметры не найдены");
        }

        SiteLayoutParametersWindow window = ServiceProviderHost.GetRequiredService<SiteLayoutParametersWindow>();

        // Получаем актуальные параметры из массы, чтобы отобразить правильные значения
        var actualParameters = GetParametersFromMass(massInstance);
        window.ViewModel.LoadParameters(actualParameters!);

        if (window.ViewModel.FootprintAreaSqM <= 0.001)
        {
            double areaInSqFt = CalculateMassArea(massInstance);
            double footprintArea = UnitManager.FootSqToMeterSq(areaInSqFt);
            window.ViewModel.FootprintAreaSqM = footprintArea;
        }

        window.ViewModel.ParametersChangedCallback = p =>
        {
            onParametersChanged?.Invoke(p);
            UpdateSaleableDensityFromMass(window.ViewModel, massInstance);
            UpdateOverallDensityFromMass(window.ViewModel, massInstance);
        };

        UpdateSaleableDensityFromMass(window.ViewModel, massInstance);
        UpdateOverallDensityFromMass(window.ViewModel, massInstance);

        if (true == window.ShowDialog())
        {
            result = window.ViewModel.GetParameters();
            window.ViewModel.IsLocked = false;
            return result is not null;
        }

        return false;
    }

    private void UpdateSaleableDensityFromMass(SiteLayoutParametersViewModel viewModel, FamilyInstance massInstance)
    {
        Parameter? densityParameter = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.SaleableDensityParam);

        if (densityParameter is null)
        {
            _logger.LogError("Mass #{Id}: parameter '{ParamName}' not found", massInstance.Id, ParameterConstants.SaleableDensityParam);
            throw new InvalidOperationException($"Параметр '{ParameterConstants.SaleableDensityParam}' не найден в массе #{massInstance.Id}.");
        }

        if (densityParameter.StorageType != StorageType.Double)
        {
            _logger.LogError("Mass #{Id}: parameter '{ParamName}' has wrong StorageType={StorageType}, expected Double",
                massInstance.Id, ParameterConstants.SaleableDensityParam, densityParameter.StorageType);
            throw new InvalidOperationException($"Неверный тип параметра '{ParameterConstants.SaleableDensityParam}': {densityParameter.StorageType}, ожидается Double");
        }

        viewModel.SaleableDensity = densityParameter.AsDouble();
    }

    private void UpdateOverallDensityFromMass(SiteLayoutParametersViewModel viewModel, FamilyInstance massInstance)
    {
        Parameter? densityParameter = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.OverallDensityParam);

        if (densityParameter is null)
        {
            _logger.LogWarning("Mass #{Id}: parameter '{ParamName}' not found", massInstance.Id, ParameterConstants.OverallDensityParam);
            return;
        }

        if (densityParameter.StorageType != StorageType.Double)
        {
            _logger.LogWarning("Mass #{Id}: parameter '{ParamName}' has wrong StorageType={StorageType}, expected Double",
                massInstance.Id, ParameterConstants.OverallDensityParam, densityParameter.StorageType);
            return;
        }

        viewModel.OverallDensity = densityParameter.AsDouble();
    }

}
