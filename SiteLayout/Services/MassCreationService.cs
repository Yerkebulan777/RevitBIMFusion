using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;
using GroupTypeId = Autodesk.Revit.DB.GroupTypeId;

namespace SiteLayout.Services;

public class MassCreationService(ILogger<MassCreationService> logger)
{
    private readonly ILogger<MassCreationService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public FamilyInstance? CreateMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel)
    {
        _logger.LogInformation("Starting site layout mass creation with {CurveCount} boundary curves", boundaryCurves.Count);

        double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

        FamilyInstance? massInstance = MassHelper.CreateMass(doc, boundaryCurves, heightInFeet, baseLevel);

        return massInstance;
    }

    public void ApplySiteLayoutToExistingMass(Document doc, FamilyInstance massInstance)
    {
        _logger.LogInformation("Applying site layout to existing mass {MassId}", massInstance.Id);

        Level? baseLevel = LevelHelper.GetBaseLevel(doc);

        if (baseLevel is null && massInstance.LevelId != ElementId.InvalidElementId)
        {
            baseLevel = doc.GetElement(massInstance.LevelId) as Level;
        }

        if (baseLevel is null)
        {
            _logger.LogWarning("Base level not found for mass {MassId}", massInstance.Id);
            return;
        }

        _logger.LogInformation("Creating mass floor on base level {LevelId}", baseLevel.Id);
        MassHelper.CreateMassFloorOnBaseLevel(doc, massInstance, baseLevel);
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

    // ...existing code...
}
