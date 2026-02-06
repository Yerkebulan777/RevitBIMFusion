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
            _logger.LogError("Cannot create mass: boundaryCurves is null or empty");
            throw new ArgumentException("Boundary curves cannot be null or empty", nameof(boundaryCurves));
        }

        if (baseLevel is null)
        {
            _logger.LogError("Cannot create mass: baseLevel is null");
            throw new ArgumentNullException(nameof(baseLevel));
        }

        double heightInFeet = UnitManager.MmToFoot(parameters.TotalHeightMm);

        _logger.LogInformation("Starting site layout mass creation with {CurveCount} boundary curves, height={Height:F3} ft ({HeightMm:F0} mm), baseLevel='{LevelName}'",
            boundaryCurves.Count, heightInFeet, parameters.TotalHeightMm, baseLevel.Name);

        // Логируем информацию о каждой кривой
        for (int i = 0; i < boundaryCurves.Count; i++)
        {
            Curve curve = boundaryCurves[i];
            _logger.LogDebug("Boundary curve {Index}: Type={CurveType}, Length={Length:F3} ft, IsBound={IsBound}, IsCyclic={IsCyclic}",
                i, curve.GetType().Name, curve.Length, curve.IsBound, curve.IsCyclic);

            if (curve.IsBound)
            {
                XYZ start = curve.GetEndPoint(0);
                XYZ end = curve.GetEndPoint(1);
                _logger.LogDebug("  Start=({X1:F3}, {Y1:F3}, {Z1:F3}), End=({X2:F3}, {Y2:F3}, {Z2:F3})",
                    start.X, start.Y, start.Z, end.X, end.Y, end.Z);
            }
        }

        try
        {
            FamilyInstance? massInstance = MassHelper.CreateMassGeometry(doc, boundaryCurves, heightInFeet, baseLevel);

            if (massInstance is null)
            {
                _logger.LogError("MassHelper.CreateMassGeometry returned null. Failed to create extrude form.");
                throw new InvalidOperationException("Не удалось создать геометрию массы. Проверьте, что линии образуют замкнутый контур и не имеют самопересечений.");
            }

            _logger.LogInformation("Mass geometry created successfully. MassInstance ID={MassId}, Type={TypeName}",
                massInstance.Id, massInstance.Symbol?.Name ?? "Unknown");

            Document familyDoc = massInstance.Document;

            _logger.LogDebug("Adding custom parameters to mass family.");

            try
            {
                FamilyHelper.CreateParameter(familyDoc.FamilyManager, ParameterConstants.TypicalFloorSaleableAreaParam, SpecTypeId.Area, SpecTypeId.Area, isInstance: false);
                FamilyHelper.CreateParameter(familyDoc.FamilyManager, ParameterConstants.AttachedCommercialAreaParam, SpecTypeId.Area, SpecTypeId.Area, isInstance: false);
                FamilyHelper.CreateParameter(familyDoc.FamilyManager, ParameterConstants.BuiltInCommercialAreaParam, SpecTypeId.Area, SpecTypeId.Area, isInstance: false);

                _logger.LogInformation("Custom parameters added successfully to mass family.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to add one or more custom parameters to mass family. This may not be critical.");
            }

            return massInstance;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            _logger.LogError(ex, "Revit InvalidOperationException while creating mass: {ErrorMessage}. This typically means the curves don't form a valid closed profile for extrusion.", ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected exception while creating mass: {ErrorType} - {ErrorMessage}",
                ex.GetType().Name, ex.Message);
            throw;
        }
    }



}
