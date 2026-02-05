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
        double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

        _logger.LogInformation("Starting site layout mass creation with {CurveCount} boundary curves", boundaryCurves.Count);

        FamilyInstance? massInstance = MassHelper.CreateMassGeometry(doc, boundaryCurves, heightInFeet, baseLevel);

        if (massInstance is not null)
        {
            Document familyDoc = massInstance.Document;

            _logger.LogInformation("Mass created successfully. Adding parameters to mass family.");

            FamilyHelper.CreateTypeParameter(familyDoc.FamilyManager, ParameterConstants.TypicalFloorSaleableAreaParam, SpecTypeId.Area, SpecTypeId.Area);
            FamilyHelper.CreateTypeParameter(familyDoc.FamilyManager, ParameterConstants.AttachedCommercialAreaParam, SpecTypeId.Area, SpecTypeId.Area);
            FamilyHelper.CreateTypeParameter(familyDoc.FamilyManager, ParameterConstants.BuiltInCommercialAreaParam, SpecTypeId.Area, SpecTypeId.Area);

            return massInstance;
        }

        throw new InvalidOperationException("Failed to create mass geometry.");
    }



}
