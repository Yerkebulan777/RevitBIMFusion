using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using GeometryUtils;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class GeometryHelper
{
    private static readonly Dictionary<ElementId, List<List<XYZ>>> _roomPolygonCache = [];


    public static void ClearRoomPolygonCache() => _roomPolygonCache.Clear();


    public static IReadOnlyDictionary<ElementId, List<List<XYZ>>> RoomPolygons => _roomPolygonCache;


    public static void RegisterRoomPolygon(Room room, IReadOnlyList<IReadOnlyList<XYZ>> loops)
    {
        var dedupedLoops = new List<List<XYZ>>(loops.Count);

        foreach (IReadOnlyList<XYZ> loopPoints in loops)
        {
            var polygon = new List<XYZ>(loopPoints.Count);

            foreach (XYZ point in loopPoints)
            {
                if (polygon.Count == 0 || !polygon[^1].IsAlmostEqualTo(point))
                {
                    polygon.Add(point);
                }
            }

            if (polygon.Count >= 3)
            {
                dedupedLoops.Add(polygon);
            }
        }

        NormalizeLoopsAsPolygonWithHoles(dedupedLoops);
        _roomPolygonCache[room.Id] = dedupedLoops;
    }


    private static void NormalizeLoopsAsPolygonWithHoles(List<List<XYZ>> loops)
    {
        if (loops.Count == 0)
        {
            return;
        }

        double[] signedAreas = new double[loops.Count];
        int outerIndex = 0;
        double bestArea = 0;

        for (int idx = 0; idx < loops.Count; idx++)
        {
            double signedArea = loops[idx].Count < 3
                ? 0
                : PlanarMath.SignedArea(loops[idx]);
            signedAreas[idx] = signedArea;
            double area = Math.Abs(signedArea);

            if (area > bestArea)
            {
                bestArea = area;
                outerIndex = idx;
            }
        }

        for (int idx = 0; idx < loops.Count; idx++)
        {
            bool shouldBeCcw = idx == outerIndex;
            bool isCcw = signedAreas[idx] > 0;

            if (isCcw != shouldBeCcw)
            {
                loops[idx].Reverse();
            }
        }
    }


    public static XYZ ResolveRoomSideNormal(
        Line segment,
        Room room,
        ILogger? logger,
        double interiorStepMm,
        double polygonProbeMm)
    {
        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return XYZ.BasisX;
        }

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        var normal = new XYZ(-direction.Y, direction.X, 0);

        if (TryGetRoomPolygon(room, out List<List<XYZ>> loops))
        {
            if (TryResolveInwardNormalByWinding(segment, loops, polygonProbeMm, _finishEdgeMatchToleranceMm, out XYZ windingNormal))
            {
                return windingNormal;
            }

            if (ProbeInwardNormal(segment, normal, interiorStepMm, point => PlanarMath.IsPointInsidePolygon(point, loops)) is XYZ polygonNormal)
            {
                return polygonNormal;
            }
        }

        if (ProbeInwardNormal(segment, normal, interiorStepMm, point => IsPointInRoom(room, point)) is XYZ roomNormal)
        {
            return roomNormal;
        }

        if (room.Location is LocationPoint locationPoint)
        {
            XYZ mid = segment.Evaluate(0.5, true);

            if (normal.DotProduct(locationPoint.Point - mid) < 0)
            {
                normal = normal.Negate();
            }

            logger?.LogWarning(
                "RoomSide fail Room {RoomId}: знак нормали взят по точке размещения помещения",
                room.Id);

            return normal;
        }

        logger?.LogError(
            "RoomSide fail Room {RoomId}: знак нормали не определён — помещение без точки размещения",
            room.Id);

        return normal;
    }


    private const double _finishEdgeMatchToleranceMm = 100.0;

    private static bool TryResolveInwardNormalByWinding(
        Line segment,
        IReadOnlyList<List<XYZ>> loops,
        double polygonProbeMm,
        double edgeMatchToleranceMm,
        out XYZ inwardNormal)
    {
        inwardNormal = null!;

        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            return false;
        }

        XYZ segDir = new XYZ(delta.X, delta.Y, 0).Normalize();
        XYZ mid = segment.Evaluate(0.5, true);

        const double parallelTolerance = 0.985;
        double maxPerpDistance = UnitManager.MmToFoot(edgeMatchToleranceMm);

        int bestLoop = -1;
        int bestEdge = -1;
        double bestScore = double.MaxValue;

        for (int loopIndex = 0; loopIndex < loops.Count; loopIndex++)
        {
            List<XYZ> polygon = loops[loopIndex];

            for (int edgeIndex = 0; edgeIndex < polygon.Count; edgeIndex++)
            {
                XYZ edgeStart = polygon[edgeIndex];
                XYZ edgeEnd = polygon[(edgeIndex + 1) % polygon.Count];
                XYZ edgeDelta = edgeEnd - edgeStart;

                if (edgeDelta.IsZeroLength())
                {
                    continue;
                }

                XYZ edgeDir = new XYZ(edgeDelta.X, edgeDelta.Y, 0).Normalize();
                double parallel = Math.Abs(segDir.DotProduct(edgeDir));

                if (parallel < parallelTolerance)
                {
                    continue;
                }

                double perpDistance = PlanarMath.DistanceToLine(mid, edgeStart, edgeDir);

                if (perpDistance > maxPerpDistance)
                {
                    continue;
                }

                double score = perpDistance + ((1.0 - parallel) * 1000.0);

                if (score < bestScore)
                {
                    bestScore = score;
                    bestLoop = loopIndex;
                    bestEdge = edgeIndex;
                }
            }
        }

        if (bestEdge < 0)
        {
            return false;
        }

        List<XYZ> matchedPolygon = loops[bestLoop];
        XYZ matchedStart = matchedPolygon[bestEdge];
        XYZ matchedEnd = matchedPolygon[(bestEdge + 1) % matchedPolygon.Count];
        XYZ matchedDir = (matchedEnd - matchedStart).Normalize();

        inwardNormal = new XYZ(-matchedDir.Y, matchedDir.X, 0);

        (bool plusInside, bool minusInside) = ProbeBothSides(mid, inwardNormal, polygonProbeMm, loops);

        if (plusInside == minusInside)
        {
            inwardNormal = null!;
            return false;
        }

        if (minusInside)
        {
            inwardNormal = inwardNormal.Negate();
        }

        return true;
    }


    private static XYZ? ProbeInwardNormal(Line segment, XYZ normal, double interiorStepMm, Func<XYZ, bool> containsPoint)
    {
        double[] sampleParameters = [0.25, 0.5, 0.75];
        foreach (double parameter in sampleParameters)
        {
            XYZ samplePoint = segment.Evaluate(parameter, true);
            for (int stepIndex = 1; stepIndex <= 5; stepIndex++)
            {
                double step = UnitManager.MmToFoot(interiorStepMm * stepIndex);
                bool plusInside = containsPoint(samplePoint + (normal * step));
                bool minusInside = containsPoint(samplePoint - (normal * step));
                if (plusInside != minusInside)
                {
                    return plusInside ? normal : normal.Negate();
                }
            }
        }

        return null;
    }

    private static (bool PlusInside, bool MinusInside) ProbeBothSides(
        XYZ mid, XYZ candidateNormal, double probeMm, IReadOnlyList<List<XYZ>> loops)
    {
        double step = UnitManager.MmToFoot(probeMm);
        return (
            PlanarMath.IsPointInsidePolygon(mid + (candidateNormal * step), loops),
            PlanarMath.IsPointInsidePolygon(mid - (candidateNormal * step), loops));
    }


    private static bool TryGetRoomPolygon(Room room, out List<List<XYZ>> loops)
    {
        if (_roomPolygonCache.TryGetValue(room.Id, out List<List<XYZ>>? cached))
        {
            loops = cached;
            return cached.Count > 0;
        }

        if (!TryBuildRoomBoundaryLoops(room, out loops))
        {
            loops = [];
            _roomPolygonCache[room.Id] = loops;
            return false;
        }

        _roomPolygonCache[room.Id] = loops;
        return true;
    }


    private static bool TryBuildRoomBoundaryLoops(Room room, out List<List<XYZ>> loops)
    {
        loops = [];

        using SpatialElementBoundaryOptions options = new()
        {
            SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
        };

        IList<IList<BoundarySegment>>? boundaryLoops = room.GetBoundarySegments(options);

        if (boundaryLoops is null || boundaryLoops.Count == 0)
        {
            return false;
        }

        var tessellatedLoops = new List<List<XYZ>>(boundaryLoops.Count);

        foreach (IList<BoundarySegment> loop in boundaryLoops)
        {
            List<XYZ> points = TessellateBoundaryLoop(loop.Select(static segment => segment.GetCurve()));

            if (points.Count >= 3)
            {
                tessellatedLoops.Add(points);
            }
        }

        if (tessellatedLoops.Count == 0)
        {
            return false;
        }

        NormalizeLoopsAsPolygonWithHoles(tessellatedLoops);
        loops = tessellatedLoops;
        return true;
    }


    public static List<XYZ> TessellateBoundaryLoop(IEnumerable<Curve> curves)
    {
        var points = new List<XYZ>();

        foreach (Curve curve in curves)
        {
            IList<XYZ> tessellated = curve.Tessellate();

            for (int idx = 0; idx < tessellated.Count - 1; idx++)
            {
                XYZ point = tessellated[idx];

                if (points.Count == 0 || !points[^1].IsAlmostEqualTo(point))
                {
                    points.Add(point);
                }
            }
        }

        return points;
    }


    public static bool IsPointInRoom(Room room, XYZ point)
    {
        if (room is null)
        {
            return false;
        }

        try
        {
            return room.Document.GetRoomAtPoint(point)?.Id == room.Id;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            return false;
        }
    }
}
