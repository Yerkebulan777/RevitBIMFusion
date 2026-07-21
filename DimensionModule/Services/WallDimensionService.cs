using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит внутреннюю цепочку размеров по наружным граням стен вдоль одного направления.</summary>
public static class WallDimensionService
{
    // ponytail: фиксированный отступ, меньше OffsetMm в GridDimensionService — цепочка стен ближе к зданию.
    private const double OffsetMm = 1000.0;

    public static bool TryCreateChain(Document doc, IList<Wall> walls, XYZ wallAxis, XYZ chainDirection, XYZ offsetDirection, ILogger? logger = null)
    {
        List<(Reference Reference, double Projection)> entries = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve locationCurve || locationCurve.Curve is not Line line)
            {
                continue; // ponytail: изогнутые/непрямые стены не поддерживаются в v1.
            }

            XYZ direction = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize();

            if (!VectorHelper.IsParallel(direction, wallAxis))
            {
                continue;
            }

            IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);

            if (faces.Count == 0)
            {
                continue;
            }

            Reference face = faces[0];
            XYZ facePoint = line.Evaluate(0.5, true);
            entries.Add((face, facePoint.DotProduct(chainDirection)));
        }

        if (entries.Count < 2)
        {
            logger?.LogDebug("Skipping wall chain: fewer than 2 exterior wall faces in this direction group.");
            return false;
        }

        entries.Sort((a, b) => a.Projection.CompareTo(b.Projection));

        double offset = UnitManager.MmToFoot(OffsetMm);
        double span = entries[^1].Projection - entries[0].Projection;

        XYZ basePoint = doc.ActiveView.Origin + (offsetDirection * offset);
        XYZ startPoint = basePoint - (chainDirection * (span / 2.0 + 1.0));
        XYZ endPoint = basePoint + (chainDirection * (span / 2.0 + 1.0));

        Line dimLine = Line.CreateBound(startPoint, endPoint);

        ReferenceArray references = new();
        foreach ((Reference reference, _) in entries)
        {
            references.Append(reference);
        }

        doc.Create.NewDimension(doc.ActiveView, dimLine, references);
        logger?.LogInformation("Created wall dimension chain with {Count} references", entries.Count);
        return true;
    }
}
