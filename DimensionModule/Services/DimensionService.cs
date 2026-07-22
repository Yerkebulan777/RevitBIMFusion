using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит цепочку размеров по наружным граням коллинеарной группы стен: линия размера
/// параллельна стенам, вынесена наружу здания на фиксированный отступ.</summary>
public static class DimensionService
{
    private const double OffsetMm = 1000.0;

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
        // Наружная ось каждой стены (середина LocationCurve + половина толщины по Orientation).
        // Стены кластера могут слегка смещаться — для линии размера берём самую наружную из них.
        List<XYZ> exteriorAxisPoints = [];
        // Крайние проекции концов осей стен — span/alongMid по серединам занижают длину цепочки.
        double alongMin = double.MaxValue;
        double alongMax = double.MinValue;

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

                    XYZ mid = line.Evaluate(0.5, true);
                    XYZ exteriorAxis = mid + (wall.Orientation * (wall.Width / 2.0));
                    exteriorAxisPoints.Add(exteriorAxis);

                    XYZ start = line.GetEndPoint(0);
                    XYZ end = line.GetEndPoint(1);
                    double startProj = start.DotProduct(wallAxis);
                    double endProj = end.DotProduct(wallAxis);
                    alongMin = Math.Min(alongMin, Math.Min(startProj, endProj));
                    alongMax = Math.Max(alongMax, Math.Max(startProj, endProj));

                    IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);

                    if (faces.Count > 0)
                    {
                        // Сортируем грани по началу оси стены (не по середине) — порядок совпадает
                        // с фактическим расположением граней вдоль условной линии фасада.
                        Reference face = faces[0];
                        double orderProj = Math.Min(startProj, endProj);
                        entries.Add((face, orderProj));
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
            // span — полная длина участка фасада по концам осей стен (не по серединам граней).
            double span = alongMax - alongMin;
            double alongMid = (alongMin + alongMax) / 2.0;

            // WHY: стены кластера почти коллинеарны, но могут слегка смещаться поперёк фасада;
            // отступ считаем от самой наружной оси (внешняя грань), а не от центра LocationCurve.
            double wallOffsetCoord = exteriorAxisPoints.Count == 0
                ? 0
                : exteriorAxisPoints.Max(p => outwardSign * p.DotProduct(outwardAxis)) / outwardSign;

            // wallAxis и outwardAxis — единичные и взаимно перпендикулярные векторы в плоскости XY,
            // поэтому точку на линии стен можно восстановить их суммой напрямую (ортонормированный базис),
            // взяв высоту вида, чтобы линия размера легла в плоскости этого плана.
            XYZ axisPoint = (wallAxis * alongMid) + (outwardAxis * wallOffsetCoord) + (XYZ.BasisZ * view.Origin.Z);

            // Отступ 1000 мм наружу от самой наружной оси стены кластера (outwardSign × outwardAxis).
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
