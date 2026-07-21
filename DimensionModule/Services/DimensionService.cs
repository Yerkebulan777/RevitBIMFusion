using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит внутреннюю цепочку размеров по наружным граням стен вдоль одного направления.</summary>
public static class DimensionService
{
    private const double OffsetMm = 1000.0;

    public static bool TryCreateChain(Document doc, View view, IList<Element> elements, XYZ wallAxis, XYZ chainDirection, ILogger? logger = null)
    {
        List<(Reference Reference, double Projection)> entries = [];

        double offset = UnitManager.MmToFoot(OffsetMm);

        foreach (Element element in elements)
        {
            if (element is not Wall wall)
            {
                continue;
            }

            if (wall.Location is LocationCurve locationCurve && locationCurve.Curve is Line line)
            {
                XYZ direction = line.Direction.Normalize();

                if (VectorHelper.IsParallel(direction, wallAxis))
                {
                    // Получаем наружные грани стены
                    IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);

                    if (faces.Count > 0)
                    {
                        Reference face = faces[0];
                        XYZ facePoint = line.Evaluate(0.5, true);
                        entries.Add((face, facePoint.DotProduct(chainDirection)));
                    }
                }
            }
        }

        if (entries.Count < 2)
        {
            logger?.LogDebug("Skipping wall chain: fewer than 2 exterior wall faces in this direction group.");
            return false;
        }

        entries.Sort((a, b) => a.Projection.CompareTo(b.Projection));
        double span = entries[^1].Projection - entries[0].Projection;

        // Создаем линию размерной цепочки
        XYZ basePoint = view.Origin + (wallAxis.Negate() * offset);
        XYZ startPoint = basePoint - (chainDirection * (span / 2.0 + 1.0));
        XYZ endPoint = basePoint + (chainDirection * (span / 2.0 + 1.0));

        var dimLine = Line.CreateBound(startPoint, endPoint);

        ReferenceArray references = new();

        foreach ((Reference reference, _) in entries)
        {
            references.Append(reference);
        }

        doc.Create.NewDimension(view, dimLine, references);
        logger?.LogInformation("Created wall dimension chain with {Count} references", entries.Count);

        return true;
    }



}
