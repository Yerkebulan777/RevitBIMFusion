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

        List<Curve> remaining = curves.Where(c => c is not null).ToList();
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

    private static XYZ MinPoint(XYZ first, XYZ second)
    {
        return ComparePoint(first, second) <= 0 ? first : second;
    }

    private static int ComparePoint(XYZ first, XYZ second)
    {
        int xCompare = first.X.CompareTo(second.X);
        if (xCompare != 0)
        {
            return xCompare;
        }

        int yCompare = first.Y.CompareTo(second.Y);
        if (yCompare != 0)
        {
            return yCompare;
        }

        return first.Z.CompareTo(second.Z);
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
    /// Рекурсивно находит максимальную площадь горизонтальной грани (направленной вниз)
    /// </summary>
    public static void GetHorizontalFaceArea(GeometryObject geometryObject, ref double maxAreaSqFt)
    {
        switch (geometryObject)
        {
            case GeometryInstance geometryInstance:

                foreach (GeometryObject instanceObject in geometryInstance.GetInstanceGeometry())
                {
                    GetHorizontalFaceArea(instanceObject, ref maxAreaSqFt);
                }
                break;

            case Solid solid when solid.Faces.Size > 0:

                XYZ direction = XYZ.BasisZ.Negate();

                foreach (Face face in solid.Faces)
                {
                    if (face is PlanarFace planarFace && planarFace.FaceNormal.IsAlmostEqualTo(direction))
                    {
                        if (planarFace.Area > maxAreaSqFt)
                        {
                            maxAreaSqFt = planarFace.Area;
                        }
                    }
                }
                break;
        }
    }


}
