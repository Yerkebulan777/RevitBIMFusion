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

        // Callback для добавления кастомных параметров внутри транзакции familyDoc
        void ConfigureParameters(Document familyDoc)
        {
            if (!familyDoc.IsFamilyDocument)
            {
                _logger.LogWarning("Cannot configure parameters: Document is not a family document.");
                return;
            }

            FamilyManager fm = familyDoc.FamilyManager;

            // 1. Добавляем общие параметры (Shared Parameters)
            // Это позволит пользователю использовать их в формулах и спецификациях
            foreach (var descriptor in ParameterConstants.ProjectSharedParameters)
            {
                try
                {
                    SharedParameterHelper.AddSharedParameterToFamily(familyDoc, doc.Application, descriptor);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("Failed to add shared param '{Name}': {Message}", descriptor.Name, ex.Message);
                }
            }

            // 2. Добавляем семейные параметры (Family Parameters), которых нет в общих
            FamilyHelper.CreateParameter(fm, ParameterConstants.TotalFloorsParam, SpecTypeId.Int.Integer, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.ParapetHeightParam, SpecTypeId.Length, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.FirstFloorHeightParam, SpecTypeId.Length, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.TypicalFloorHeightParam, SpecTypeId.Length, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.SiteAreaParameterName, SpecTypeId.Area, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.TypicalFloorSaleableAreaParam, SpecTypeId.Area, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.SaleableBuiltInCommercialAreaParam, SpecTypeId.Area, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.SaleableAttachedCommercialAreaParam, SpecTypeId.Area, GroupTypeId.Data, isInstance: false);
            FamilyHelper.CreateParameter(fm, ParameterConstants.CreatedFromLinesParam, SpecTypeId.Boolean.YesNo, GroupTypeId.Data, isInstance: false, value: 1);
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
