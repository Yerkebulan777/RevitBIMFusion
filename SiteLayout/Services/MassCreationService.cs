using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;
using System.Text;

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

        _logger.LogInformation("Creating mass: {Count} curves, H={Height:F0}mm, level='{Level}'",
            boundaryCurves.Count, parameters.TotalHeightMm, baseLevel.Name);

        FamilyInstance? massInstance = MassHelper.CreateMassGeometry(doc, boundaryCurves, heightInFeet, baseLevel);

        if (massInstance is null)
        {
            throw new InvalidOperationException("Не удалось создать геометрию массы. Проверьте замкнутость контура.");
        }

        int addedParams = AddCustomParameters(massInstance.Document.FamilyManager);

        _logger.LogInformation("Mass #{Id} created, {ParamCount} params added", massInstance.Id, addedParams);

        return massInstance;
    }

    private int AddCustomParameters(FamilyManager familyManager)
    {
        string[] paramNames =
        [
            ParameterConstants.TypicalFloorSaleableAreaParam,
            ParameterConstants.AttachedCommercialAreaParam,
            ParameterConstants.BuiltInCommercialAreaParam
        ];

        int added = 0;
        StringBuilder? failed = null;

        foreach (string paramName in paramNames)
        {
            if (TryCreateParameter(familyManager, paramName))
            {
                added++;
            }
            else
            {
                failed ??= new StringBuilder();
                if (failed.Length > 0) failed.Append(", ");
                failed.Append(paramName);
            }
        }

        if (failed is { Length: > 0 })
        {
            _logger.LogWarning("Failed params: {Params}", failed.ToString());
        }

        return added;
    }

    private static bool TryCreateParameter(FamilyManager familyManager, string paramName)
    {
        return FamilyHelper.CreateParameter(familyManager, paramName, SpecTypeId.Area, SpecTypeId.Area, isInstance: false) is not null;
    }
}
