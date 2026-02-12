using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using SiteLayout.Models;

namespace SiteLayout.Services;

public class MassCreationService(
    ILogger<MassCreationService> logger,
    MassFamilyParameterizationService parameterizationService)
{
    private readonly ILogger<MassCreationService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly MassFamilyParameterizationService _parameterizationService =
        parameterizationService ?? throw new ArgumentNullException(nameof(parameterizationService));

    public FamilyInstance? CreateMass(Document doc, IList<Curve> boundaryCurves, SiteLayoutParameters parameters, Level baseLevel)
    {
        if (boundaryCurves is null || boundaryCurves.Count == 0)
        {
            _logger.LogError("CreateMass called with null or empty boundary curves");
            throw new ArgumentException("Boundary curves cannot be null or empty", nameof(boundaryCurves));
        }

        if (baseLevel is null)
        {
            _logger.LogError("CreateMass called with null baseLevel");
            throw new ArgumentNullException(nameof(baseLevel));
        }

        double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

        _logger.LogInformation("Creating mass: {Count} curves, H={Height:F0}mm ({HeightFt:F2}ft), level='{Level}', floors={Floors}",
            boundaryCurves.Count, parameters.TotalHeightMm, heightInFeet, baseLevel.Name, parameters.TotalFloorsCount);

        void ConfigureParameters(Document familyDoc)
        {
            if (!familyDoc.IsFamilyDocument)
            {
                _logger.LogWarning("Cannot configure parameters: Document is not a family document.");
                return;
            }

            _ = _parameterizationService.EnsureFamilyParameters(
                familyDoc,
                doc.Application,
                markCreatedFromLines: true);
        }

        FamilyInstance? massInstance = MassHelper.CreateMassGeometry(doc, boundaryCurves, heightInFeet, baseLevel, ConfigureParameters);

        if (massInstance is null)
        {
            _logger.LogError("MassHelper.CreateMassGeometry returned null for {Count} curves, H={HeightFt:F2}ft, level='{Level}'",
                boundaryCurves.Count, heightInFeet, baseLevel.Name);
            throw new InvalidOperationException("Не удалось создать геометрию массы. Проверьте замкнутость контура.");
        }

        _logger.LogInformation("Mass #{Id} created successfully", massInstance.Id);

        return massInstance;
    }
}
