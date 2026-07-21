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
        // Грани цепочки собираем как (Reference, Projection): Reference — что размечаем,
        // Projection — координата вдоль chainDirection, нужна только чтобы отсортировать грани
        // по порядку следования вдоль цепочки перед построением размера.
        List<(Reference Reference, double Projection)> entries = [];

        // Цепочка размера идёт поперёк направления стен: поворачиваем wallAxis на 90°
        // вокруг вертикали (Z), чтобы получить ось, вдоль которой выстраиваются размерные грани.
        XYZ chainDirection = XYZ.BasisZ.CrossProduct(wallAxis);

        double offset = UnitManager.MmToFoot(OffsetMm);

        // Проходим по всем элементам группы и оставляем только стены, идущие
        // параллельно wallAxis (это стены одного направления, для которых строим общую цепочку).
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
                        // Берём первую наружную грань стены и её проекцию на chainDirection
                        // (точка — середина оси стены), чтобы определить положение грани в цепочке.
                        Reference face = faces[0];
                        XYZ facePoint = line.Evaluate(0.5, true);
                        entries.Add((face, facePoint.DotProduct(chainDirection)));
                    }
                }
            }
        }

        // Цепочка размера имеет смысл только когда есть минимум 2 грани для простановки между ними.
        if (entries.Count >= 2)
        {
            // Сортируем грани по положению вдоль цепочки — размер должен идти
            // от одного края группы стен к другому по порядку, а не вразнобой.
            entries.Sort((a, b) => a.Projection.CompareTo(b.Projection));
            // span — расстояние между самой первой и самой последней гранью,
            // используется ниже чтобы линия размера перекрывала все грани целиком.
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

            // Revit требует ReferenceArray (не IList<Reference>) для API создания размера,
            // поэтому переносим уже отсортированные references в этот специфичный тип.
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
