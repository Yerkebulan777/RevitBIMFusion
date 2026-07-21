using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит внутреннюю цепочку размеров по наружным граням стен вдоль одного направления.</summary>
public static class DimensionService
{
    private const double OffsetMm = 1000.0;

    public static bool TryCreateChain(Document doc, View view, IList<Element> elements, XYZ wallAxis, ILogger? logger = null)
    {
        XYZ chainDirection = XYZ.BasisZ.CrossProduct(wallAxis);

        List<(Reference Reference, double Projection)> entries = [];

        double offset = UnitManager.MmToFoot(OffsetMm);

        foreach (Element element in elements)
        {
            if (element is Wall wall && wall.Location is LocationCurve locationCurve && locationCurve.Curve is Line line)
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

        if (entries.Count >= 2)
        {
            entries.Sort((a, b) => a.Projection.CompareTo(b.Projection));
            double span = entries[^1].Projection - entries[0].Projection;

            // Отступаем от начала координат вида на offset против оси стен (wallAxis) —
            // так линия размера ляжет параллельно стенам, не пересекая их.

            XYZ basePoint = view.Origin + (wallAxis.Negate() * offset);
            // От базовой точки тянем линию в обе стороны вдоль направления цепочки (chainDirection)
            // на половину span (расстояние между крайними гранями) плюс 1 фут запаса,
            // чтобы линия размера гарантированно перекрывала все выносимые грани.
            XYZ startPoint = basePoint - (chainDirection * ((span / 2.0) + 1.0));
            XYZ endPoint = basePoint + (chainDirection * ((span / 2.0) + 1.0));

            var dimLine = Line.CreateBound(startPoint, endPoint);

            ReferenceArray references = new();

            foreach ((Reference reference, _) in entries)
            {
                references.Append(reference);
            }

            _ = doc.Create.NewDimension(view, dimLine, references);
            logger?.LogInformation("Created wall dimension chain with {Count} references", entries.Count);

            return true;
        }

        logger?.LogDebug("Skipping wall chain: fewer than 2 exterior wall faces in this direction group.");
        return false;
    }



}
