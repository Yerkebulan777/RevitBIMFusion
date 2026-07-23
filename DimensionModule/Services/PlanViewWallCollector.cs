using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace DimensionModule.Services;

/// <summary>Собирает стены уровня вида (включая скрытые на виде) и точки room separation для hull.</summary>
public static class PlanViewWallCollector
{
    public sealed record CollectResult(IReadOnlyList<Wall> Walls, IReadOnlyList<XYZ> SeparationHullPoints);

    public static CollectResult Collect(Document doc, ViewPlan view, ILogger? logger = null)
    {
        Level? level = view.GenLevel;
        if (level is null)
        {
            logger?.LogWarning("View '{View}' has no GenLevel — no walls collected", view.Name);
            return new CollectResult([], []);
        }

        var levelFilter = new ElementLevelFilter(level.Id);

        List<Wall> walls = doc.CollectElements()
            .OfClass<Wall>()
            .WherePasses(levelFilter)
            .Cast<Wall>()
            .ToList();

        var separationPoints = new List<XYZ>();

        foreach (Element element in doc.CollectElements()
            .OfCategory(BuiltInCategory.OST_RoomSeparationLines)
            .WherePasses(levelFilter))
        {
            if (element.Location is LocationCurve locationCurve)
            {
                separationPoints.Add(locationCurve.Curve.GetEndPoint(0));
                separationPoints.Add(locationCurve.Curve.GetEndPoint(1));
            }
        }

        logger?.LogInformation(
            "Level '{Level}': {Walls} walls (incl. hidden on view), {SepLines} room separation endpoints for hull",
            level.Name,
            walls.Count,
            separationPoints.Count);

        return new CollectResult(walls, separationPoints);
    }
}
