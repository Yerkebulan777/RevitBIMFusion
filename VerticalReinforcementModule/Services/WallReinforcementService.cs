using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using VerticalReinforcementModule.Models;

namespace VerticalReinforcementModule.Services;

/// <summary>
/// Строит базовую схему вертикального армирования для выбранной стены.
/// </summary>
public sealed class WallReinforcementService(ILogger<WallReinforcementService> logger)
{
    public IReadOnlyList<ReinforcementSegment> BuildSegments(Wall wall, WallReinforcementRequest request)
    {
        if (wall is null)
        {
            throw new ArgumentNullException(nameof(wall));
        }

        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        if (request.DiameterMm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "DiameterMm must be > 0.");
        }

        if (request.StepMm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "StepMm must be > 0.");
        }

        logger.LogInformation(
            "Building reinforcement plan for wall {WallId} with diameter {DiameterMm} mm and step {StepMm} mm.",
            wall.Id,
            request.DiameterMm,
            request.StepMm);

        Curve? curve = wall.Location is LocationCurve locationCurve ? locationCurve.Curve : null;
        if (curve is null)
        {
            return Array.Empty<ReinforcementSegment>();
        }

        var segments = new List<ReinforcementSegment>();
        double startFeet = request.UseStartOffset ? request.OffsetMm / 304.8 : 0.0;
        double spacingFeet = request.StepMm / 304.8;
        double diameterFeet = Math.Max(0.001, request.DiameterMm / 304.8);

        for (double offsetFeet = startFeet; offsetFeet < curve.Length; offsetFeet += spacingFeet)
        {
            double endFeet = Math.Min(offsetFeet + diameterFeet, curve.Length);
            XYZ startPoint = curve.Evaluate(offsetFeet, false);
            XYZ endPoint = curve.Evaluate(endFeet, false);

            segments.Add(new ReinforcementSegment(
                startPoint.X,
                startPoint.Y,
                endPoint.X,
                endPoint.Y,
                request.DiameterMm,
                request.StepMm));
        }

        return segments;
    }
}
