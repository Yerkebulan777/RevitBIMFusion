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

                    if (ShowParametersWindow(existingParams, isLocked: false, (p) => ApplyParametersToMass(doc, existingMass, p), out resultParameters))
                    {
                        _logger.LogInformation("Applied to existing mass. ID={MassId}", existingMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                        instanceMass = existingMass;
                    }
                }

                if (сurves is IList<Curve> curveList && curveList.Count > 3)
                {
                    SiteLayoutParameters? loadedParams = SettingsService.LoadLastParameters();

                    if (ShowParametersWindow(loadedParams, isLocked: false, null, out resultParameters))
                    {
                        FamilyInstance? createdMass = _service.CreateMass(doc, curveList, resultParameters!, baseLevel!);
                        _logger.LogInformation("Mass created successfully. ID={MassId}", createdMass?.Id);
                        SettingsService.SaveParameters(resultParameters!);
                        instanceMass = createdMass;
                    }
                }

                /// Обновление параметров площади и привязка глобального параметра
                if (instanceMass is not null && resultParameters is not null)
                {
                    double footprintArea = UnitManager.FootSqToMeterSq(CalculateMassArea(instanceMass));
                    _logger.LogInformation("Start updating mass area {Area} m²", footprintArea);
                    MassHelper.CreateMassFloorOnBaseLevel(doc, instanceMass, baseLevel);
                    resultParameters.TotalBuildingAreaMeterSq = footprintArea;
                    ApplyParametersToMass(doc, instanceMass, resultParameters);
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


    private void EnsureLandAreaGlobalParameter(Document doc)
    {
        GlobalParameter? globalParameter = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, ParameterConstants.LandAreaParameterName, SpecTypeId.Area);

        _logger.LogDebug("Ensured global parameter '{ParameterName}' exists.", globalParameter?.Name);
    }


    private void BindLandAreaGlobalParameter(Document doc, FamilyInstance massInstance)
    {
        Parameter? landAreaParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.SiteAreaParameterName);

        GlobalParameter? globalParam = GlobalParameterHelper.GetOrCreateGlobalParameter(doc, ParameterConstants.LandAreaParameterName, SpecTypeId.Area);

        if (globalParam is null)
        {
            throw new ArgumentNullException(nameof(globalParam), $"Параметр '{ParameterConstants.LandAreaParameterName}' не найден.");
        }
        if (landAreaParam is null)
        {
            throw new ArgumentNullException(nameof(landAreaParam), $"Параметр '{ParameterConstants.SiteAreaParameterName}' не найден.");
        }

        if (landAreaParam is null)
        {
            _logger.LogWarning("Family parameter '{ParamName}' not found", ParameterConstants.SiteAreaParameterName);
            return;
        }

        TransactionHelper.CreateTransaction(doc, "Связь глобального параметра", () =>
        {
            bool success = GlobalParameterHelper.AssociateParameterWithGlobal(landAreaParam, globalParam.Id);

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
        Parameter? totalFloorsParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TotalFloorsParameterName);
        Parameter? parapetParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.ParapetHeightParameterName);
        Parameter? firstFloorParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.FirstFloorHeightParameterName);
        Parameter? typicalFloorParam = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TypicalFloorHeightParameterName);
        Parameter? totalBuildingArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TotalBuildingAreaParameterName);

        // Новые параметры
        Parameter? typicalFloorSaleableArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.TypicalFloorSaleableAreaParameterName);
        Parameter? builtInCommercialArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.BuiltInCommercialAreaParameterName);
        Parameter? attachedCommercialArea = ParameterHelper.GetInstanceOrTypeParameter(massInstance, ParameterConstants.AttachedCommercialAreaParameterName);

        // Проверки на null (выбросить исключение если параметр отсутствует)
        ArgumentGuard.ThrowIfNull(landArea, $"Параметр '{ParameterConstants.SiteAreaParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(parapetParam, $"Параметр '{ParameterConstants.ParapetHeightParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(totalFloorsParam, $"Параметр '{ParameterConstants.TotalFloorsParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(firstFloorParam, $"Параметр '{ParameterConstants.FirstFloorHeightParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(totalBuildingArea, $"Параметр '{ParameterConstants.TotalBuildingAreaParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(typicalFloorParam, $"Параметр '{ParameterConstants.TypicalFloorHeightParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(builtInCommercialArea, $"Параметр '{ParameterConstants.BuiltInCommercialAreaParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(attachedCommercialArea, $"Параметр '{ParameterConstants.AttachedCommercialAreaParameterName}' не найден.");
        ArgumentGuard.ThrowIfNull(typicalFloorSaleableArea, $"Параметр '{ParameterConstants.TypicalFloorSaleableAreaParameterName}' не найден.");

        // Маркер может отсутствовать (для семейств созданных вручную)
        return new SiteLayoutParameters
        {
            TotalFloorsCount = GetFloorCountFromParameter(totalFloorsParam!),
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
        TransactionHelper.CreateTransaction(doc, "Обновить параметры семейства формы", () =>
        {
            // Существующие параметры
            SetFloorCountParameter(massInstance, parameters.TotalFloorsCount);
            ParameterHelper.SetInstanceOrTypeValue(massInstance, ParameterConstants.ParapetHeightParameterName, UnitManager.MmToFoot(parameters.ParapetHeightMm), StorageType.Double);
            ParameterHelper.SetInstanceOrTypeValue(massInstance, ParameterConstants.FirstFloorHeightParameterName, UnitManager.MmToFoot(parameters.FirstFloorHeightMm), StorageType.Double);
            ParameterHelper.SetInstanceOrTypeValue(massInstance, ParameterConstants.TypicalFloorHeightParameterName, UnitManager.MmToFoot(parameters.TypicalFloorHeightMm), StorageType.Double);
            ParameterHelper.SetInstanceOrTypeValue(massInstance, ParameterConstants.TotalBuildingAreaParameterName, UnitManager.MeterSqToFootSq(parameters.TotalBuildingAreaMeterSq), StorageType.Double);

            // Новые параметры
            ParameterHelper.SetInstanceOrTypeValue(massInstance, ParameterConstants.TypicalFloorSaleableAreaParameterName, UnitManager.MeterSqToFootSq(parameters.TypicalFloorSaleableAreaSqM), StorageType.Double);
            ParameterHelper.SetInstanceOrTypeValue(massInstance, ParameterConstants.AttachedCommercialAreaParameterName, UnitManager.MeterSqToFootSq(parameters.AttachedCommercialAreaSqM), StorageType.Double);
            ParameterHelper.SetInstanceOrTypeValue(massInstance, ParameterConstants.BuiltInCommercialAreaParameterName, UnitManager.MeterSqToFootSq(parameters.BuiltInCommercialAreaSqM), StorageType.Double);
        });
    }

    private static int GetFloorCountFromParameter(Parameter parameter)
    {
        return parameter.StorageType switch
        {
            StorageType.Integer => parameter.AsInteger(),
            StorageType.Double => (int)Math.Round(parameter.AsDouble()),
            StorageType.String => int.TryParse(parameter.AsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0,
            _ => 0
        };
    }

    private static void SetFloorCountParameter(Element element, int value)
    {
        Parameter? parameter = ParameterHelper.GetInstanceOrTypeParameter(element, ParameterConstants.TotalFloorsParameterName);

        if (parameter is null)
        {
            throw new ArgumentNullException(nameof(parameter), $"Параметр '{ParameterConstants.TotalFloorsParameterName}' не найден.");
        }

        if (parameter.IsReadOnly)
        {
            return;
        }

        switch (parameter.StorageType)
        {
            case StorageType.Integer:
                _ = parameter.Set(value);
                break;
            case StorageType.Double:
                _ = parameter.Set((double)value);
                break;
            case StorageType.String:
                _ = parameter.Set(value.ToString(CultureInfo.InvariantCulture));
                break;
            default:
                throw new InvalidOperationException($"Неверный тип {parameter.Definition.Name}");
        }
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
        string typeName = string.Format(CultureInfo.InvariantCulture, "{0} {1}x{2}x{3}м",
            familyName,
            FormatDimension(sizeX),
            FormatDimension(sizeY),
            FormatDimension(sizeZ));

        massInstance.SetTypeName(typeName);
    }

    private static string FormatDimension(double length)
    {
        return UnitManager.FootToMt(length).ToString("0.###", CultureInfo.InvariantCulture);
    }

    private bool ShowParametersWindow(SiteLayoutParameters? parameters, bool isLocked, Action<SiteLayoutParameters>? onParametersChanged, out SiteLayoutParameters? result)
    {
        result = null;
        bool dialogResult = false;

        if (parameters is null)
        {
            throw new InvalidOperationException("Параметры не найдены");
        }

        SiteLayoutParametersWindow window = ServiceProviderHost.GetRequiredService<SiteLayoutParametersWindow>();

        window.ViewModel.LoadParameters(parameters);
        window.ViewModel.IsLocked = isLocked;
        window.ViewModel.ParametersChangedCallback = onParametersChanged;

        if (true == window.ShowDialog())
        {
            result = window.ViewModel.GetParameters();
            dialogResult = result is not null;
        }

        return dialogResult;
    }


    private static void ConfigureFamilyTypeParameters(FamilyManager familyManager)
    {
        // Параметры площадей
        CreateTypeParameter(familyManager, ParameterConstants.TypicalFloorSaleableAreaParameterName, SpecTypeId.Area);
        CreateTypeParameter(familyManager, ParameterConstants.AttachedCommercialAreaParameterName, SpecTypeId.Area);
        CreateTypeParameter(familyManager, ParameterConstants.BuiltInCommercialAreaParameterName, SpecTypeId.Area);
    }

    private static void CreateTypeParameter(FamilyManager familyManager, string paramName, ForgeTypeId specTypeId)
    {
        FamilyParameter? existing = familyManager.get_Parameter(paramName);
        if (existing == null)
        {
            _ = familyManager.AddParameter(paramName, GroupTypeId.Data, specTypeId, isInstance: false);
        }
    }

    private static void SetFamilyTypeAreaParameter(FamilySymbol symbol, string paramName, double areaValueSqFt)
    {
        Parameter? param = symbol.LookupParameter(paramName);

        if (param is not null && !param.IsReadOnly)
        {
            _ = param.Set(areaValueSqFt);
        }
    }



}
