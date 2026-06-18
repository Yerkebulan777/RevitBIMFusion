using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace RevitUtils.Helpers;

public static class GeometryHelper
{
    public static XYZ GetLocationPoint(Element element)
    {
        XYZ locationPoint = XYZ.Zero;

        BoundingBoxXYZ bbox = element.get_BoundingBox(null);

        if (element.Location is LocationPoint locationPnt)
        {
            locationPoint = locationPnt.Point;
        }
        if (element.Location is LocationCurve locationCurve)
        {
            locationPoint = locationCurve.Curve.Evaluate(0.5, true);
        }

        if (bbox != null && bbox.Enabled)
        {
            XYZ bboxCenter = (bbox.Min + bbox.Max) * 0.5;
            locationPoint = (locationPoint + bboxCenter) * 0.5;
        }

        return locationPoint;
    }

    public static List<Element> GetElementsInRoom(IList<Element> elements, Room room)
    {
        Document document = room.Document;
        List<Element> elementsInRoom = [];

        foreach (Element element in elements)
        {
            XYZ location = GetLocationPoint(element);

            if (!location.IsZeroLength())
            {
                Room parkingRoom = document.GetRoomAtPoint(location);

                if (parkingRoom?.Id == room.Id)
                {
                    elementsInRoom.Add(element);
                }
            }
        }

        return elementsInRoom;
    }


    public static List<Element> SortElementsByPosition(List<Element> elements)
    {
        IEnumerable<Element> sortedQuery = from elem in elements
                                           let locationPoint = GetLocationPoint(elem)
                                           orderby Math.Round(locationPoint.Z) ascending,
                                                   Math.Round(locationPoint.Y) descending,
                                                   Math.Round(locationPoint.X) ascending
                                           select elem;

        return [.. sortedQuery];
    }


    public static XYZ CalculateRoomCentroid(Room room)
    {
        XYZ centroid = XYZ.Zero;

        if (room.Location is LocationPoint locationPoint)
        {
            centroid = locationPoint.Point;

            List<XYZ> boundaryPoints = [];

            if (room.Perimeter > 0)
            {
                SpatialElementBoundaryOptions options = new()
                {
                    SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish
                };

                foreach (IList<BoundarySegment> segmentLoop in room.GetBoundarySegments(options))
                {
                    foreach (BoundarySegment segment in segmentLoop)
                    {
                        Curve curve = segment.GetCurve();
                        boundaryPoints.Add(curve.GetEndPoint(0));
                        boundaryPoints.Add(curve.GetEndPoint(1));
                    }
                }

                centroid = VectorHelper.CalculateCentroid(boundaryPoints);
            }
        }

        return centroid;
    }

    public static IList<Curve> SortCurvesContiguous(IList<Curve> curves)
    {
        const double defaultJoinToleranceMm = 5.0;
        const double maxJoinToleranceMm = 30.0;

        return SortCurvesContiguous(
            curves,
            joinTolerance: UnitManager.MmToFoot(defaultJoinToleranceMm),
            maxJoinTolerance: UnitManager.MmToFoot(maxJoinToleranceMm),
            requireClosedLoop: true);
    }

    public static IList<Curve> SortCurvesContiguous(IList<Curve> curves, double joinTolerance, double maxJoinTolerance, bool requireClosedLoop)
    {
        if (curves is null)
        {
            throw new ArgumentNullException(nameof(curves));
        }

        if (joinTolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(joinTolerance), joinTolerance, "Join tolerance must be > 0.");
        }

        if (maxJoinTolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxJoinTolerance), maxJoinTolerance, "Max join tolerance must be > 0.");
        }

        if (maxJoinTolerance < joinTolerance)
        {
            maxJoinTolerance = joinTolerance;
        }

        var remaining = curves.Where(c => c is not null).ToList();
        if (remaining.Count == 0)
        {
            return [];
        }

        int startIndex = FindDeterministicStartCurveIndex(remaining);
        Curve startCurve = remaining[startIndex];
        remaining.RemoveAt(startIndex);

        List<Curve> sorted = [startCurve];
        double tolerance = joinTolerance;
        double toleranceEps = UnitManager.MmToFoot(0.1);

        while (remaining.Count > 0)
        {
            XYZ chainStart = sorted[0].GetEndPoint(0);
            XYZ chainEnd = sorted[sorted.Count - 1].GetEndPoint(1);

            Candidate? best = FindBestCandidate(remaining, chainStart, chainEnd, tolerance);
            if (best is null)
            {
                double nearestDistance = FindNearestDistance(remaining, chainStart, chainEnd);
                if (nearestDistance <= maxJoinTolerance && tolerance < maxJoinTolerance)
                {
                    tolerance = Math.Min(maxJoinTolerance, Math.Max(tolerance * 2.0, nearestDistance + toleranceEps));
                    continue;
                }

                throw CreateNotContiguousException(nearestDistance, tolerance, maxJoinTolerance);
            }

            Curve nextCurve = remaining[best.Value.Index];
            remaining.RemoveAt(best.Value.Index);

            if (best.Value.Reversed)
            {
                nextCurve = nextCurve.CreateReversed();
            }

            if (best.Value.AttachToEnd)
            {
                nextCurve = SnapCurveEndpoint(nextCurve, endpointIndex: 0, chainEnd, tolerance);
                sorted.Add(nextCurve);
            }
            else
            {
                nextCurve = SnapCurveEndpoint(nextCurve, endpointIndex: 1, chainStart, tolerance);
                sorted.Insert(0, nextCurve);
            }
        }

        if (requireClosedLoop && sorted.Count > 1)
        {
            XYZ loopStart = sorted[0].GetEndPoint(0);
            XYZ loopEnd = sorted[sorted.Count - 1].GetEndPoint(1);
            double closureGap = loopStart.DistanceTo(loopEnd);

            if (closureGap > tolerance)
            {
                if (closureGap <= maxJoinTolerance)
                {
                    double closureTolerance = Math.Min(maxJoinTolerance, Math.Max(tolerance, closureGap + toleranceEps));
                    sorted[sorted.Count - 1] = SnapCurveEndpoint(sorted[sorted.Count - 1], endpointIndex: 1, loopStart, closureTolerance);
                }
                else
                {
                    throw CreateNotClosedLoopException(closureGap, tolerance, maxJoinTolerance);
                }
            }
            else
            {
                sorted[sorted.Count - 1] = SnapCurveEndpoint(sorted[sorted.Count - 1], endpointIndex: 1, loopStart, tolerance);
            }
        }

        return sorted;
    }

    private readonly record struct Candidate(int Index, bool AttachToEnd, bool Reversed, double Distance);

    private static int FindDeterministicStartCurveIndex(List<Curve> curves)
    {
        int bestIndex = 0;
        XYZ bestPoint = MinPoint(curves[0].GetEndPoint(0), curves[0].GetEndPoint(1));

        for (int i = 1; i < curves.Count; i++)
        {
            Curve curve = curves[i];
            XYZ candidatePoint = MinPoint(curve.GetEndPoint(0), curve.GetEndPoint(1));

            if (ComparePoint(candidatePoint, bestPoint) < 0)
            {
                bestIndex = i;
                bestPoint = candidatePoint;
            }
        }

        return bestIndex;
    }

    private static Candidate? FindBestCandidate(List<Curve> remaining, XYZ chainStart, XYZ chainEnd, double tolerance)
    {
        Candidate? best = null;

        for (int i = 0; i < remaining.Count; i++)
        {
            Curve curve = remaining[i];
            XYZ p0 = curve.GetEndPoint(0);
            XYZ p1 = curve.GetEndPoint(1);

            ConsiderCandidate(i, attachToEnd: true, reversed: false, p0.DistanceTo(chainEnd));
            ConsiderCandidate(i, attachToEnd: true, reversed: true, p1.DistanceTo(chainEnd));
            ConsiderCandidate(i, attachToEnd: false, reversed: false, p1.DistanceTo(chainStart));
            ConsiderCandidate(i, attachToEnd: false, reversed: true, p0.DistanceTo(chainStart));

            void ConsiderCandidate(int index, bool attachToEnd, bool reversed, double distance)
            {
                if (distance > tolerance)
                {
                    return;
                }

                if (best is null || distance < best.Value.Distance)
                {
                    best = new Candidate(index, attachToEnd, reversed, distance);
                }
            }
        }

        return best;
    }

    private static double FindNearestDistance(List<Curve> remaining, XYZ chainStart, XYZ chainEnd)
    {
        double min = double.PositiveInfinity;

        foreach (Curve curve in remaining)
        {
            XYZ p0 = curve.GetEndPoint(0);
            XYZ p1 = curve.GetEndPoint(1);

            min = Math.Min(min, p0.DistanceTo(chainEnd));
            min = Math.Min(min, p1.DistanceTo(chainEnd));
            min = Math.Min(min, p0.DistanceTo(chainStart));
            min = Math.Min(min, p1.DistanceTo(chainStart));
        }

        return min;
    }

    private static Curve SnapCurveEndpoint(Curve curve, int endpointIndex, XYZ targetPoint, double tolerance)
    {
        if (endpointIndex is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(endpointIndex), endpointIndex, "Endpoint index must be 0 or 1.");
        }

        XYZ currentPoint = curve.GetEndPoint(endpointIndex);
        double distance = currentPoint.DistanceTo(targetPoint);
        if (distance <= 0 || distance > tolerance)
        {
            return curve;
        }

        switch (curve)
        {
            case Line:
                XYZ otherLinePoint = curve.GetEndPoint(1 - endpointIndex);
                XYZ lineStart = endpointIndex == 0 ? targetPoint : otherLinePoint;
                XYZ lineEnd = endpointIndex == 1 ? targetPoint : otherLinePoint;
                return lineStart.DistanceTo(lineEnd) > 0 ? Line.CreateBound(lineStart, lineEnd) : curve;

            case Arc arc:
                XYZ arcStart = endpointIndex == 0 ? targetPoint : curve.GetEndPoint(0);
                XYZ arcEnd = endpointIndex == 1 ? targetPoint : curve.GetEndPoint(1);
                XYZ arcMid = arc.Evaluate(0.5, true);

                XYZ center = arc.Center;
                XYZ normal = arc.Normal;

                arcStart = ProjectToPlane(arcStart, center, normal);
                arcEnd = ProjectToPlane(arcEnd, center, normal);
                arcMid = ProjectToPlane(arcMid, center, normal);

                try
                {
                    return Arc.Create(arcStart, arcEnd, arcMid);
                }
                catch
                {
                    return curve;
                }

            default:
                return curve;
        }
    }

    private static XYZ ProjectToPlane(XYZ point, XYZ planeOrigin, XYZ planeNormal)
    {
        XYZ normal = planeNormal.Normalize();
        double signedDistance = (point - planeOrigin).DotProduct(normal);
        return point - normal.Multiply(signedDistance);
    }

    private static InvalidOperationException CreateNotContiguousException(double minGap, double tolerance, double maxTolerance)
    {
        return new InvalidOperationException(
            "Выбранные линии не образуют непрерывный контур. Проверьте стыковку линий."
            + (double.IsInfinity(minGap)
                ? string.Empty
                : $" Минимальный разрыв: ~{FormatMm(minGap)} мм (допуск {FormatMm(tolerance)} мм, максимум {FormatMm(maxTolerance)} мм)."));
    }

    private static InvalidOperationException CreateNotClosedLoopException(double closureGap, double tolerance, double maxTolerance)
    {
        return new InvalidOperationException(
            "Контур не замкнут. Проверьте стыковку линий."
            + $" Разрыв между началом и концом: ~{FormatMm(closureGap)} мм (допуск {FormatMm(tolerance)} мм, максимум {FormatMm(maxTolerance)} мм).");
    }

    private static string FormatMm(double feet)
    {
        const double feetToMillimeters = 304.8;
        double mm = feet * feetToMillimeters;
        return Math.Round(mm, 1).ToString();
    }

    private static XYZ MinPoint(XYZ first, XYZ second) => ComparePoint(first, second) <= 0 ? first : second;

    private static int ComparePoint(XYZ first, XYZ second)
    {
        int xCompare = first.X.CompareTo(second.X);
        if (xCompare != 0)
        {
            return xCompare;
        }

        int yCompare = first.Y.CompareTo(second.Y);
        return yCompare != 0 ? yCompare : first.Z.CompareTo(second.Z);
    }

    /// <summary>
    /// Вычисляет площадь плоского замкнутого контура (поддерживает дуги через тесселляцию)
    /// </summary>
    public static double CalculatePolygonArea(IList<Curve> curves)
    {
        if (curves == null || curves.Count < 3)
        {
            return 0.0;
        }

        IList<Curve> sortedCurves = SortCurvesContiguous(curves);

        // Тесселлируем все кривые (включая дуги) в точки
        List<XYZ> vertices = [];

        foreach (Curve curve in sortedCurves)
        {
            IList<XYZ> tessellated = curve.Tessellate();

            // Добавляем все точки кроме последней (она совпадает с первой точкой следующей кривой)
            for (int i = 0; i < tessellated.Count - 1; i++)
            {
                vertices.Add(tessellated[i]);
            }
        }

        if (vertices.Count < 3)
        {
            return 0.0;
        }

        // Формула Shoelace для расчёта площади многоугольника
        double area = 0.0;
        int n = vertices.Count;

        for (int i = 0; i < n; i++)
        {
            XYZ current = vertices[i];
            XYZ next = vertices[(i + 1) % n];

            area += (current.X * next.Y) - (next.X * current.Y);
        }

        return Math.Abs(area) / 2.0;
    }

    /// <summary>
    /// Рекурсивно суммирует объём всех Solid в геометрии (в кубических футах).
    /// </summary>
    public static double GetSolidVolume(GeometryObject geometryObject)
    {
        switch (geometryObject)
        {
            case GeometryInstance geometryInstance:
                double sum = 0.0;
                foreach (GeometryObject instanceObject in geometryInstance.GetInstanceGeometry())
                {
                    sum += GetSolidVolume(instanceObject);
                }
                return sum;

            case Solid solid when solid.Volume > 0:
                return solid.Volume;

            default:
                return 0.0;
        }
    }

    /// <summary>
    /// Рекурсивно находит максимальную площадь нижней горизонтальной грани (Footprint).
    /// </summary>
    public static void GetMaxHorizontalDownFaceArea(GeometryObject geometryObject, ref double maxAreaSqFt)
    {
        switch (geometryObject)
        {
            case GeometryInstance geometryInstance:

                foreach (GeometryObject instanceObject in geometryInstance.GetInstanceGeometry())
                {
                    GetMaxHorizontalDownFaceArea(instanceObject, ref maxAreaSqFt);
                }
                break;

            case Solid solid when solid.Faces.Size > 0:

                double horizontalArea = 0.0;

                foreach (Face face in solid.Faces)
                {
                    if (!TryGetHorizontalFaceNormal(face, out XYZ? normal))
                    {
                        continue;
                    }

                    if (normal!.IsAlmostEqualTo(XYZ.BasisZ.Negate()))
                    {
                        horizontalArea += GetHorizontalFaceArea(face);
                    }
                }

                if (horizontalArea > maxAreaSqFt)
                {
                    maxAreaSqFt = horizontalArea;
                }
                break;
        }
    }

    private static double GetHorizontalFaceArea(Face face)
    {
        try
        {
            IList<CurveLoop> loops = face.GetEdgesAsCurveLoops();
            if (loops == null || loops.Count == 0)
            {
                return face.Area;
            }

            foreach (CurveLoop loop in loops)
            {
                foreach (Curve curve in loop)
                {
                    if (curve is not Line)
                    {
                        return face.Area;
                    }
                }
            }

            double outerArea = 0.0;
            double innerAreas = 0.0;

            foreach (CurveLoop loop in loops)
            {
                double loopArea = CalculatePolygonArea(loop.ToList());
                if (loopArea <= 0.0)
                {
                    continue;
                }

                if (loopArea > outerArea)
                {
                    innerAreas += outerArea;
                    outerArea = loopArea;
                }
                else
                {
                    innerAreas += loopArea;
                }
            }

            double result = outerArea - innerAreas;
            return result > 0.0 ? result : Math.Abs(face.Area);
        }
        catch
        {
            return face.Area;
        }
    }

    private static bool TryGetHorizontalFaceNormal(Face face, out XYZ? normal)
    {
        normal = null;

        if (face is PlanarFace planarFace)
        {
            normal = planarFace.FaceNormal;
            return true;
        }

        try
        {
            BoundingBoxUV bbox = face.GetBoundingBox();
            UV center = (bbox.Min + bbox.Max) / 2.0;
            normal = face.ComputeNormal(center);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Обеспечивает ориентацию контура по часовой стрелке.
    /// Если контур ориентирован против часовой стрелки, список инвертируется и каждая кривая разворачивается.
    /// </summary>
    public static IList<Curve> EnsureClockwise(IList<Curve> curves, XYZ normal)
    {
        var loop = CurveLoop.Create(curves);

        // Если CounterClockwise (против часовой) -> True (для BasisZ это "вверх", стандартно)
        // Мы хотим Clockwise.
        return loop.IsCounterclockwise(normal) ? ReverseCurves(curves) : curves;
    }

    private static IList<Curve> ReverseCurves(IList<Curve> curves)
    {
        var reversed = new List<Curve>(curves.Count);

        // Идем с конца списка к началу
        for (int i = curves.Count - 1; i >= 0; i--)
        {
            reversed.Add(curves[i].CreateReversed());
        }

        return reversed;
    }

    /// <summary>
    /// Проверяет, имеет ли набор кривых самопересечения.
    /// Возвращает кортеж (индекс1, индекс2) первой пересекающейся пары, или null, если пересечений нет.
    /// Считается, что кривые упорядочены (i соединяется с i+1).
    /// </summary>
    public static (int Index1, int Index2)? GetSelfIntersection(IList<Curve> curves)
    {
        if (curves == null || curves.Count < 3)
        {
            return null;
        }

        // Проверяем каждую кривую со всеми остальными не-смежными кривыми
        for (int i = 0; i < curves.Count; i++)
        {
            // Смежными для i являются (i-1) и (i+1).
            // Для i=0 смежный "предыдущий" это count-1 (если замкнуто), но мы передаем список, который *должен* быть замкнут,
            // но даже если не замкнут, пересечение count-1 и 0 это стык.
            // Проще говоря, проверяем i со всеми j > i+1.
            // Исключение: если i=0, то j=count-1 это тоже смежный (замыкающий), его не проверяем как пересечение.

            for (int j = i + 2; j < curves.Count; j++)
            {
                // Если это первая и последняя кривая - они должны стыковаться, а не пересекаться "внутри".
                // Если они пересекаются в концах - это ок.
                // IntersectionResultArray не возвращает endpoints если они просто touch.

                if (i == 0 && j == curves.Count - 1)
                {
                    continue;
                }

                Curve curve1 = curves[i];
                Curve curve2 = curves[j];

                // Быстрая проверка bound box
                if (!BoundingBoxIntersects(curve1, curve2))
                {
                    continue;
                }

                SetComparisonResult result;
                int overlapCount;
#if !REVIT2026
                result = curve1.Intersect(curve2, out IntersectionResultArray intersectionResults);
                overlapCount = intersectionResults?.Size ?? 0;
#else
                // WHY: Curve.Intersect(Curve, out IntersectionResultArray) is deprecated in Revit 2026.
                // The replacement API (Curve.Intersect(Curve, CurveIntersectResultOption) → CurveIntersectResult)
                // has a different shape (OverlapCount, Result==Overlap semantics) and requires a
                // dedicated migration pass with semantics review (see ROADMAP.md M0 follow-ups).
                // Until that migration is reviewed, keep the deprecated overload on R26 and silence
                // the deprecation warning — the behaviour is identical for the SetComparisonResult.Overlap
                // and Size>0 branches we actually use here.
#pragma warning disable CS0618
                result = curve1.Intersect(curve2, out IntersectionResultArray intersectionResults);
                overlapCount = intersectionResults?.Size ?? 0;
#pragma warning restore CS0618
#endif

                if (result == SetComparisonResult.Overlap)
                {
                    // Если кривые накладываются (Overlap) - это точно самопересечение/дубликат
                    return (i, j);
                }

                if (overlapCount > 0)
                {
                    // Если есть точки пересечения
                    // Нужно убедиться, что это не просто стык (хотя мы исключили смежные индексы,
                    // но вдруг геометрия хитрая).
                    // Для несмежных линий любое касание - подозрительно, но если касание в endpoint...
                    // В чистом контуре несмежные линии вообще не должны касаться.
                    return (i, j);
                }
            }
        }

        return null;
    }

    private static bool BoundingBoxIntersects(Curve c1, Curve c2)
    {
        // Очень грубая проверка, но быстрая.
        // GetBoundingBox возвращает box в координатах модели (если нет трансформации).
        // У Curve метода GetBoundingBox напрямую нет (есть у Element), но можно через approx.
        // Упростим:
        XYZ p1_0 = c1.GetEndPoint(0);
        XYZ p1_1 = c1.GetEndPoint(1);
        double minX1 = Math.Min(p1_0.X, p1_1.X);
        double maxX1 = Math.Max(p1_0.X, p1_1.X);
        double minY1 = Math.Min(p1_0.Y, p1_1.Y);
        double maxY1 = Math.Max(p1_0.Y, p1_1.Y);
        // (Z игнорируем так как работаем в проекции или считаем что они в одной плоскости)

        XYZ p2_0 = c2.GetEndPoint(0);
        XYZ p2_1 = c2.GetEndPoint(1);
        double minX2 = Math.Min(p2_0.X, p2_1.X);
        double maxX2 = Math.Max(p2_0.X, p2_1.X);
        double minY2 = Math.Min(p2_0.Y, p2_1.Y);
        double maxY2 = Math.Max(p2_0.Y, p2_1.Y);

        return minX1 <= maxX2 && maxX1 >= minX2 &&
               minY1 <= maxY2 && maxY1 >= minY2;
    }
}
