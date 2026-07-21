using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит внешнюю цепочку размеров по осям вдоль одного направления.</summary>
public static class GridDimensionService
{
    // ponytail: фиксированный отступ вместо TaskFile.Options — контракт пока не передаёт параметры команд.
    private const double OffsetMm = 3000.0;

    public static bool TryCreateChain(Document doc, View view, IList<Grid> grids, XYZ chainDirection, XYZ offsetDirection, ILogger? logger = null)
    {
        if (grids.Count < 2)
        {
            logger?.LogDebug("Skipping grid chain: fewer than 2 grids in this direction group.");
            return false;
        }

        double offset = UnitManager.MmToFoot(OffsetMm);

        List<(Grid Grid, double Projection)> ordered = [.. grids
            .Select(grid => (Grid: grid, Point: ((Line)grid.Curve).GetEndPoint(0)))
            .Select(entry => (entry.Grid, Projection: entry.Point.DotProduct(chainDirection)))
            .OrderBy(entry => entry.Projection)];

        XYZ anyGridPoint = ((Line)ordered[0].Grid.Curve).GetEndPoint(0);
        XYZ basePoint = anyGridPoint + (offsetDirection * offset);

        double span = ordered[^1].Projection - ordered[0].Projection;
        XYZ startPoint = basePoint - (chainDirection * (span / 2.0 + 1.0));
        XYZ endPoint = basePoint + (chainDirection * (span / 2.0 + 1.0));

        Line dimLine = Line.CreateBound(startPoint, endPoint);

        ReferenceArray references = new();
        foreach ((Grid grid, _) in ordered)
        {
            references.Append(new Reference(grid));
        }

        doc.Create.NewDimension(view, dimLine, references);
        logger?.LogInformation("Created grid dimension chain with {Count} references", ordered.Count);
        return true;
    }
}
