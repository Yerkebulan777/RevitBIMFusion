using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Подбирает стены, идущие параллельно заданной оси (Grid) и лежащие в пределах допуска от неё.</summary>
public static class WallGridMatcher
{
    public static List<Wall> Find(IList<Wall> walls, Grid grid, double maxDist, ILogger? logger = null)
    {
        List<Wall> result = [];
        if (grid.Curve is not Line gl)
        {
            logger?.LogDebug("Grid '{Name}' is not linear — skipped", grid.Name);
            return result;
        }

        XYZ gDir = gl.Direction.Normalize();
        XYZ gOrigin = gl.GetEndPoint(0);
        int nonLinear = 0;
        int nonParallel = 0;
        int parallel = 0;
        double? closestParallelDistance = null;
        ElementId? closestParallelWallId = null;
        double? closestWallMidZ = null;
        // ponytail: диагностическое окно шире допуска — дамп при неудаче показывает, какие стены
        // были рядом, но отсеялись (например, на 1100 мм при допуске 1000 мм).
        double dumpMaxDist = UnitManager.MmToFoot(2500.0);
        List<(ElementId Id, double Distance)> nearWalls = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                nonLinear++;
                continue;
            }

            XYZ wDir = wl.Direction.Normalize();
            if (!VectorHelper.IsParallel(wDir, gDir))
            {
                nonParallel++;
                continue;
            }
            parallel++;

            XYZ wMid = wl.Evaluate(0.5, true);
            // ponytail: 2D-проекция — на виде плана вертикальное смещение (подвал на −3 м
            // относительно оси на отметке 0) не должно считаться боковым расстоянием до оси;
            // иначе все стены уровня оказываются «дальше допуска» ровно на высоту уровня.
            double distance = VectorHelper.DistanceToLine(
                new XYZ(wMid.X, wMid.Y, 0), new XYZ(gOrigin.X, gOrigin.Y, 0), gDir);
            if (!closestParallelDistance.HasValue || distance < closestParallelDistance.Value)
            {
                closestParallelDistance = distance;
                closestParallelWallId = wall.Id;
                closestWallMidZ = wMid.Z;
            }

            if (distance <= dumpMaxDist)
            {
                nearWalls.Add((wall.Id, distance));
            }

            if (distance <= maxDist)
            {
                result.Add(wall);
            }
        }

        if (result.Count > 0)
        {
            logger?.LogDebug("Grid '{Name}': {Matched}/{Parallel} parallel walls within tolerance", grid.Name, result.Count, parallel);
            return result;
        }

        if (parallel == 0)
        {
            logger?.LogInformation(
                "Grid '{Name}': no parallel walls (total {Total}, non-linear {NonLinear}, non-parallel {NonParallel})",
                grid.Name,
                walls.Count,
                nonLinear,
                nonParallel);
            return result;
        }

        logger?.LogInformation(
            "Grid '{Name}': {Parallel} parallel walls found, but all farther than tolerance {ToleranceMm:F0} mm (closest wall {WallId}, distance {DistanceMm:F0} mm)",
            grid.Name,
            parallel,
            UnitManager.FootToMm(maxDist, 0),
            closestParallelWallId?.ToString() ?? "n/a",
            UnitManager.FootToMm(closestParallelDistance ?? 0, 0));
        logger?.LogDebug(
            "Grid '{Name}': grid Z={GridZ:F3} m, closest parallel wall Z={WallZ:F3} m — distance measured in plan (XY) only",
            grid.Name,
            UnitManager.FootToMt(gOrigin.Z, 3),
            UnitManager.FootToMt(closestWallMidZ ?? 0, 3));
        if (nearWalls.Count > 0)
        {
            logger?.LogDebug(
                "Grid '{Name}': parallel walls within 2500 mm — {Walls}",
                grid.Name,
                string.Join(", ", nearWalls.OrderBy(n => n.Distance).Select(n => $"{n.Id}={UnitManager.FootToMm(n.Distance, 0)} mm")));
        }
        return result;
    }
}
