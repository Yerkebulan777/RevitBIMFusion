using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;

namespace SiteLayout.Services;

public class MassCreationService(ILogger<MassCreationService> logger)
{
    private readonly ILogger<MassCreationService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public FamilyInstance? CreateMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel)
    {
        if (boundaryCurves is null || boundaryCurves.Count == 0)
        {
            throw new ArgumentException("Boundary curves cannot be null or empty", nameof(boundaryCurves));
        }

        if (baseLevel is null)
        {
            throw new ArgumentNullException(nameof(baseLevel));
        }

        double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

        _logger.LogInformation("Creating mass with {CurveCount} curves, height={Height:F1}ft, level='{LevelName}'",
            boundaryCurves.Count, heightInFeet, baseLevel.Name);

        FamilyInstance? massInstance = MassHelper.CreateMassGeometry(doc, boundaryCurves, heightInFeet, baseLevel);

        if (massInstance is null)
        {
            throw new InvalidOperationException("Не удалось создать геометрию массы. Проверьте, что линии образуют замкнутый контур и не имеют самопересечений.");
        }

        _logger.LogInformation("Mass created. ID={MassId}", massInstance.Id);

        AddCustomParameters(massInstance.Document.FamilyManager);

        return massInstance;
    }

    private void AddCustomParameters(FamilyManager familyManager)
    {
        if (!TryCreateParameter(familyManager, ParameterConstants.TypicalFloorSaleableAreaParam))
        {
            _logger.LogWarning("Failed to add parameter: {ParamName}", ParameterConstants.TypicalFloorSaleableAreaParam);
        }

        if (!TryCreateParameter(familyManager, ParameterConstants.AttachedCommercialAreaParam))
        {
            _logger.LogWarning("Failed to add parameter: {ParamName}", ParameterConstants.AttachedCommercialAreaParam);
        }

        if (!TryCreateParameter(familyManager, ParameterConstants.BuiltInCommercialAreaParam))
        {
            _logger.LogWarning("Failed to add parameter: {ParamName}", ParameterConstants.BuiltInCommercialAreaParam);
        }
    }

    private static bool TryCreateParameter(FamilyManager familyManager, string paramName)
    {
        return FamilyHelper.CreateParameter(familyManager, paramName, SpecTypeId.Area, SpecTypeId.Area, isInstance: false) is not null;
    }
}
