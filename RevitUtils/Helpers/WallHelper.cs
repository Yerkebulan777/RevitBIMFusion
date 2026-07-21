using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>Выделение наружных (периметральных) стен по алгоритму Pekshev/RevitFindExteriorWalls.</summary>
public static class WallHelper
{
    private const double Tolerance = 0.0001;
    private const double RayLength = 1000.0;

    /// <summary>Возвращает только наружные стены из заданного списка.
    /// WHY: двухпроходная фильтрация — сначала ray-casting по перпендикуляру
    /// (стена наружная, если её пересекают только с одной стороны),
    /// затем распространение по торцевым соединениям в уже найденный контур.</summary>
    public static List<Wall> FindExteriorWalls(List<Wall> walls)
    {
        if (walls.Count > 5)
        {
            // ponytail: DimensionService размерит только прямые стены — кривые в фильтрации не участвуют
            var candidates = walls
                .Where(w => w.Location is LocationCurve lc && lc.Curve is Line)
                .ToList();

            if (candidates.Count < 2)
            {
                return candidates;
            }

            List<Wall> exterior = new(candidates.Count);
            HashSet<ElementId> exteriorIds = [];

            // Pass 1 — ray-casting
            foreach (Wall wall in candidates)
            {
                if (IsExteriorByRay(wall, candidates))
                {
                    exterior.Add(wall);
                    _ = exteriorIds.Add(wall.Id);
                }
            }

            // Pass 2 — распространение по торцам
            bool progress = true;
            int guard = 0;
            while (progress && guard++ < 1000)
            {
                progress = false;
                foreach (Wall wall in candidates)
                {
                    if (exteriorIds.Contains(wall.Id))
                    {
                        continue;
                    }

                    List<Wall> joined = GetJoinedWalls(wall, candidates, exterior);
                    // Отклонение от эталона: требуем минимум одно соединение —
                    // эталон при пустом списке тоже добавлял стену, что приводило к продвижению изолированных стен.
                    if (joined.Count > 0 && joined.All(w => exteriorIds.Contains(w.Id)))
                    {
                        exterior.Add(wall);
                        _ = exteriorIds.Add(wall.Id);
                        progress = true;
                    }
                }
            }

            return exterior;
        }

        return walls;
    }

    private static bool IsExteriorByRay(Wall wall, List<Wall> all)
    {
        var lc = (LocationCurve)wall.Location;
        var line = (Line)lc.Curve;
        XYZ p0 = line.GetEndPoint(0);
        XYZ p1 = line.GetEndPoint(1);
        XYZ mid = (p0 + p1) * 0.5;
        XYZ orientation = wall.Orientation;

        // Три пробных сегмента для точности: первая половина, целая, вторая половина
        Curve[] probes = { Line.CreateBound(p0, mid), line, Line.CreateBound(mid, p1) };

        foreach (Curve probe in probes)
        {
            XYZ probeMid = (probe.GetEndPoint(0) + probe.GetEndPoint(1)) * 0.5;
            var leftRay = Line.CreateBound(probeMid, probeMid - (orientation * RayLength));
            var rightRay = Line.CreateBound(probeMid, probeMid + (orientation * RayLength));

            int leftHits = 0;
            int rightHits = 0;
            foreach (Wall other in all)
            {
                if (other.Id == wall.Id)
                {
                    continue;
                }

                if (other.Location is not LocationCurve olc)
                {
                    continue;
                }

                Curve otherCurve = olc.Curve;

                // Пропуск перпендикулярных стен — они стыкуются по торцу, а не перекрывают по фронту
                if (otherCurve is Line ol &&
                    VectorHelper.IsPerpendicular(line.Direction, ol.Direction, Tolerance))
                {
                    continue;
                }

                if (IntersectsInPlan(leftRay, otherCurve, out _))
                {
                    leftHits++;
                }

                if (IntersectsInPlan(rightRay, otherCurve, out _))
                {
                    rightHits++;
                }
            }

            // Наружная = пересечения ровно с одной стороны (вторая свободна)
            bool oneSided = leftHits == 0 != (rightHits == 0);
            if (!oneSided)
            {
                return false;
            }
        }

        return true;
    }

    private static List<Wall> GetJoinedWalls(Wall wall, List<Wall> all, List<Wall> exterior)
    {
        var lc = (LocationCurve)wall.Location;
        Curve curve = lc.Curve;
        XYZ p0 = curve.GetEndPoint(0);
        XYZ p1 = curve.GetEndPoint(1);
        List<Wall> result = [];
        HashSet<ElementId> seen = [];
        HashSet<ElementId> allIds = new(all.Select(w => w.Id));

        // Соединения по торцам (Revit wall join)
        foreach (int end in new[] { 0, 1 })
        {
            foreach (Element e in lc.get_ElementsAtJoin(end))
            {
                if (e.Id == wall.Id || !allIds.Contains(e.Id) || !seen.Add(e.Id))
                {
                    continue;
                }

                result.Add((Wall)e);
            }
        }

        // Пересечения кривой в точке торца с уже найденными наружными стенами
        foreach (Wall ex in exterior)
        {
            if (ex.Id == wall.Id || seen.Contains(ex.Id))
            {
                continue;
            }

            if (ex.Location is not LocationCurve elc)
            {
                continue;
            }

            Curve exCurve = elc.Curve;

            // Пропуск перпендикулярных стен
            if (exCurve is Line l2 && curve is Line l1 && VectorHelper.IsPerpendicular(l1.Direction, l2.Direction, Tolerance))
            {
                continue;
            }

            if (IntersectsInPlan(curve, exCurve, out IntersectionResultArray arr) && arr.Size == 1)
            {
                XYZ hit = arr.get_Item(0).XYZPoint;
                if (Math.Abs(hit.DistanceTo(p0)) < Tolerance ||
                    Math.Abs(hit.DistanceTo(p1)) < Tolerance)
                {
                    result.Add(ex);
                    _ = seen.Add(ex.Id);
                }
            }
        }

        return result;
    }

    private static bool IntersectsInPlan(Curve a, Curve b, out IntersectionResultArray arr)
    {
        // Стены всегда вертикальны — выравниваем Z обеих кривых по середине a для теста в плане
        double z = ((a.GetEndPoint(0) + a.GetEndPoint(1)) * 0.5).Z;
        arr = new IntersectionResultArray();
        Curve? flat = FlattenZ(b, z);
        return flat is not null && GeometryHelper.IntersectCurves(a, flat, out arr) == SetComparisonResult.Overlap;
    }

    private static Curve? FlattenZ(Curve curve, double z)
    {
        if (curve is Line l)
        {
            return Line.CreateBound(
                new XYZ(l.GetEndPoint(0).X, l.GetEndPoint(0).Y, z),
                new XYZ(l.GetEndPoint(1).X, l.GetEndPoint(1).Y, z));
        }

        if (curve is Arc a)
        {
            XYZ mid = a.Evaluate(0.5, true);
            return Arc.Create(
                new XYZ(a.GetEndPoint(0).X, a.GetEndPoint(0).Y, z),
                new XYZ(a.GetEndPoint(1).X, a.GetEndPoint(1).Y, z),
                new XYZ(mid.X, mid.Y, z));
        }

        return null;
    }
}
