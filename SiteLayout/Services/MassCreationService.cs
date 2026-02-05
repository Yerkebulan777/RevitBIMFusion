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
        double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

        _logger.LogInformation("Starting site layout mass creation with {CurveCount} boundary curves", boundaryCurves.Count);

        return MassHelper.CreateMassGeometry(doc, boundaryCurves, heightInFeet, baseLevel);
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

}
