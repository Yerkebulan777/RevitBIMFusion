using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит цепочку размеров по наружным граням коллинеарной группы стен: линия размера
/// параллельна стенам, вынесена наружу здания на фиксированный отступ.</summary>
public static class DimensionService
{
    private const double OffsetMm = 1200.0;

    public static bool TryCreateChain(Document doc, View view, IList<Element> elements, XYZ wallAxis, ILogger? logger = null)
    {
        // wallAxis приходит из кластеризатора (канонический вектор направления стен кластера) —
        // единственный источник истины, вызывающий код не дублирует канонизацию.

        // Грани цепочки: (Reference, Projection). Reference — что размечаем (наружная грань стены).
        // Projection — координата вдоль wallAxis (вдоль самой оси/стены), а не поперёк —
        // размер должен идти вдоль оси, значит и сортировать/раскладывать грани нужно по этой же координате.
        List<(Reference Reference, double Projection)> entries = [];

        // outwardAxis перпендикулярен wallAxis (поворот на 90° вокруг вертикали Z) —
        // используется только для выноса линии размера в сторону, наружу от здания.
        XYZ outwardAxis = XYZ.BasisZ.CrossProduct(wallAxis);

        double offset = UnitManager.MmToFoot(OffsetMm);

        // Знак направления "наружу" определяем один раз по первой подходящей стене:
        // Wall.Orientation — нормаль стены с учётом Flip, всегда указывает наружу от здания.
        // Сравниваем её с outwardAxis, чтобы понять, в какую из двух сторон отступать от стен.
        double outwardSign = 0;
        int skippedNoFace = 0;
        // Середины стен кластера — нужны после цикла, чтобы вычислить координату "поперёк"
        // линии размера (стены колинеарны, их смещения вдоль outwardAxis почти равны).
        List<XYZ> midPoints = [];

        foreach (Element element in elements)
        {
            if (element is Wall wall && wall.Location is LocationCurve locationCurve && locationCurve.Curve is Line line)
            {
                XYZ direction = line.Direction.Normalize();

                if (VectorHelper.IsParallel(direction, wallAxis))
                {
                    if (outwardSign == 0)
                    {
                        // Если ещё не определили направление наружу, делаем это по первой попавшейся стене.
                        outwardSign = wall.Orientation.DotProduct(outwardAxis) >= 0 ? 1.0 : -1.0;
                        logger?.LogDebug("Outward sign resolved to {Sign} from first wall {Id}", outwardSign, wall.Id);
                    }

                    midPoints.Add(line.Evaluate(0.5, true));

                    IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);

                    if (faces.Count > 0)
                    {
                        // Берём первую наружную грань стены и её проекцию на wallAxis
                        // (точка — середина оси стены), чтобы определить положение грани вдоль цепочки.
                        Reference face = faces[0];
                        XYZ facePoint = line.Evaluate(0.5, true);
                        entries.Add((face, facePoint.DotProduct(wallAxis)));
                    }
                    else
                    {
                        skippedNoFace++;
                    }
                }
            }
        }

        logger?.LogDebug(
            "Chain along [{X:F2},{Y:F2}]: {Entries} faces, skipped {Skipped} walls without exterior face",
            wallAxis.X, wallAxis.Y, entries.Count, skippedNoFace);

        // Цепочка размера имеет смысл только когда есть минимум 2 грани для простановки между ними.
        // outwardSign всегда установлен вместе с первой попавшей в entries гранью (см. цикл выше).
        if (entries.Count >= 2)
        {
            // Сортируем грани по положению вдоль оси — размер должен идти
            // от одного края группы стен к другому по порядку, а не вразнобой.
            entries.Sort((a, b) => a.Projection.CompareTo(b.Projection));
            // span — расстояние вдоль оси между самой первой и самой последней гранью,
            // используется ниже чтобы линия размера перекрывала все грани целиком.
            double span = entries[^1].Projection - entries[0].Projection;
            double alongMid = (entries[0].Projection + entries[^1].Projection) / 2.0;

            // WHY: стены кластера колинеарны, их смещения вдоль outwardAxis почти равны;
            // берём среднее как опорную координату "поперёк" — на ней лежит линия размера.
            double wallOffsetCoord = midPoints.Count == 0
                ? 0
                : midPoints.Average(p => p.DotProduct(outwardAxis));

            // wallAxis и outwardAxis — единичные и взаимно перпендикулярные векторы в плоскости XY,
            // поэтому точку на линии стен можно восстановить их суммой напрямую (ортонормированный базис),
            // взяв высоту вида, чтобы линия размера легла в плоскости этого плана.
            XYZ axisPoint = (wallAxis * alongMid) + (outwardAxis * wallOffsetCoord) + (XYZ.BasisZ * view.Origin.Z);

            // Отступаем от точки на оси наружу (outwardSign) на offset (1200 мм) —
            // так линия размера ляжет параллельно оси, снаружи здания, не пересекая стены.
            XYZ basePoint = axisPoint + (outwardAxis * (outwardSign * offset));

            // От базовой точки тянем линию в обе стороны вдоль оси (wallAxis)
            // на половину span (расстояние между крайними гранями) плюс 1 фут запаса,
            // чтобы линия размера гарантированно перекрывала все выносимые грани.
            XYZ startPoint = basePoint - (wallAxis * ((span / 2.0) + 1.0));
            XYZ endPoint = basePoint + (wallAxis * ((span / 2.0) + 1.0));

            var dimLine = Line.CreateBound(startPoint, endPoint);

            // Revit требует ReferenceArray (не IList<Reference>) для API создания размера,
            // поэтому переносим уже отсортированные references в этот специфичный тип.
            ReferenceArray references = new();

            foreach ((Reference reference, _) in entries)
            {
                references.Append(reference);
            }

            _ = doc.Create.NewDimension(view, dimLine, references);
            logger?.LogInformation("Created dimension chain: {Count} faces, span {Span:F2} ft, sign {Sign}", entries.Count, span, outwardSign);

            return true;
        }

        logger?.LogDebug("Skipping wall chain: {Count} face(s) < 2 required", entries.Count);
        return false;
    }
}
