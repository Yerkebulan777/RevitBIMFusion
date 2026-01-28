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
    private const string TotalBuildingAreaParameterName = "Общая площадь здания";
    private const double HorizontalNormalTolerance = 1e-6;
    private const double HorizontalZTolerance = 1e-4;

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

                            if (!TryUpdateTotalBuildingArea(doc, existingMass, out string areaMessage))
                            {
                                _logger.LogWarning("Failed to update total building area for mass {MassId}. Reason: {Reason}", existingMass?.Id, areaMessage);
                                message = areaMessage;
                                return Result.Failed;
                            }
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

    private bool TryUpdateTotalBuildingArea(Document doc, FamilyInstance massInstance, out string message)
    {
        message = string.Empty;

        if (!TryGetLowestHorizontalFaceArea(massInstance, out double area, out double minZ))
        {
            message = "Не удалось найти нижнюю горизонтальную поверхность формы.";
            return false;
        }

        if (!TrySetTotalBuildingAreaParameter(doc, massInstance, area, out message))
        {
            return false;
        }

        _logger.LogInformation("Total building area updated. MassId={MassId}, Area={Area}, Z={Z}", massInstance.Id, area, minZ);
        return true;
    }

    private bool TrySetTotalBuildingAreaParameter(Document doc, FamilyInstance massInstance, double area, out string message)
    {
        message = string.Empty;

        Parameter? areaParam = massInstance.Symbol.LookupParameter(TotalBuildingAreaParameterName);
        string parameterScope = "type";

        if (areaParam is null)
        {
            areaParam = massInstance.LookupParameter(TotalBuildingAreaParameterName);
            parameterScope = "instance";
        }

        if (areaParam is null)
        {
            message = $"Параметр \"{TotalBuildingAreaParameterName}\" не найден у формы.";
            return false;
        }

        if (areaParam.IsReadOnly)
        {
            message = $"Параметр \"{TotalBuildingAreaParameterName}\" доступен только для чтения.";
            return false;
        }

        using Transaction transaction = new(doc, "Update Total Building Area");
        if (transaction.Start() != TransactionStatus.Started)
        {
            message = "Не удалось начать транзакцию для обновления площади.";
            return false;
        }

        bool setResult = areaParam.Set(area);

        if (!setResult)
        {
            _ = transaction.RollBack();
            message = "Не удалось установить значение площади для параметра формы.";
            return false;
        }

        _ = transaction.Commit();
        _logger.LogInformation("Updated {Scope} parameter \"{ParameterName}\" with area {Area}", parameterScope, TotalBuildingAreaParameterName, area);
        return true;
    }

    private static bool TryGetLowestHorizontalFaceArea(Element element, out double area, out double minZ)
    {
        area = 0;
        minZ = double.PositiveInfinity;

        Options options = new()
        {
            ComputeReferences = false,
            IncludeNonVisibleObjects = true,
            DetailLevel = ViewDetailLevel.Fine
        };

        GeometryElement? geometryElement = element.get_Geometry(options);
        if (geometryElement is null)
        {
            return false;
        }

        List<(double Z, double Area)> horizontalFaces = [];

        foreach (Face face in EnumerateFaces(geometryElement))
        {
            if (face is PlanarFace planarFace && IsHorizontal(planarFace))
            {
                horizontalFaces.Add((planarFace.Origin.Z, planarFace.Area));
            }
        }

        if (horizontalFaces.Count == 0)
        {
            return false;
        }

        minZ = horizontalFaces.Min(item => item.Z);
        area = horizontalFaces.Where(item => Math.Abs(item.Z - minZ) <= HorizontalZTolerance)
            .Sum(item => item.Area);

        return area > 0;
    }

    private static bool IsHorizontal(PlanarFace planarFace)
    {
        XYZ normal = planarFace.FaceNormal;
        if (normal.IsZeroLength())
        {
            return false;
        }

        double dot = Math.Abs(normal.Normalize().DotProduct(XYZ.BasisZ));
        return 1.0 - dot <= HorizontalNormalTolerance;
    }

    private static IEnumerable<Face> EnumerateFaces(GeometryElement geometryElement)
    {
        foreach (GeometryObject geometryObject in geometryElement)
        {
            foreach (Face face in EnumerateFaces(geometryObject, Transform.Identity))
            {
                yield return face;
            }
        }
    }

    private static IEnumerable<Face> EnumerateFaces(GeometryObject geometryObject, Transform currentTransform)
    {
        switch (geometryObject)
        {
            case Solid solid:
                if (solid.Faces.Size == 0)
                {
                    yield break;
                }

                Solid solidToUse = currentTransform.IsIdentity ? solid : SolidUtils.CreateTransformed(solid, currentTransform);

                foreach (Face face in solidToUse.Faces)
                {
                    yield return face;
                }
                break;
            case GeometryInstance geometryInstance:
                GeometryElement symbolGeometry = geometryInstance.GetSymbolGeometry();
                Transform combinedTransform = currentTransform.IsIdentity
                    ? geometryInstance.Transform
                    : currentTransform.Multiply(geometryInstance.Transform);

                foreach (GeometryObject nested in symbolGeometry)
                {
                    foreach (Face face in EnumerateFaces(nested, combinedTransform))
                    {
                        yield return face;
                    }
                }
                break;
            case GeometryElement nestedElement:
                foreach (GeometryObject nested in nestedElement)
                {
                    foreach (Face face in EnumerateFaces(nested, currentTransform))
                    {
                        yield return face;
                    }
                }
                break;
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
