using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Rooms;

internal static class RoomLineReach
{
    private const double RoomHoleGridMaxReachMm = 3000.0;
    private const double BrickworkGridMaxReachMm = 1500.0;
    private const double DistanceEpsilon = 1e-9;

    internal readonly record struct Limits(double MinHalfWidth, double MaxReach, double WallMaxReach, double PastWall, double HalfSquare, double PerimeterHalfSquare)
    {
        public static Limits FromThresholds() => new(
            UnitManager.MmToFoot(DimensionThresholds.WallMinWidthMm) / 2.0,
            UnitManager.MmToFoot(DimensionThresholds.ReachMaxMm),
            UnitManager.MmToFoot(DimensionThresholds.ReachToWallMaxMm),
            UnitManager.MmToFoot(DimensionThresholds.ReachPastWallMm),
            UnitManager.MmToFoot(DimensionThresholds.RoomSquareMm) * 0.5,
            UnitManager.MmToFoot(DimensionThresholds.PerimeterSquareMm) * 0.5);
    }

    internal readonly record struct ReachTargets(
        IReadOnlyList<PlanWallAxes.Axis> Grids,
        IReadOnlyList<PlanWallAxes.Axis> Walls,
        IReadOnlyList<ColumnCenter>? Columns = null);

    internal enum ReachTarget
    {
        None = 0,
        Grid,
        Wall,
        CrossingGrid,
        AuxiliaryWall,
        Column,
        WallEnd,
    }

    internal readonly record struct Reach(double Distance, ReachTarget Target, long HostId = 0);

    private readonly record struct EndRay(RoomLineCornerJoin.AxisSpan Line, double Along, XYZ Direction);

    internal static (DimLine Line, IReadOnlyList<RoomRef> Entered) WithEnteredRooms(DimLine line, DimLine moved, IReadOnlyList<RoomOutline> outlines)
    {
        bool minExtended = moved.AlongMin < line.AlongMin;
        bool maxExtended = moved.AlongMax > line.AlongMax;
        if ((!minExtended && !maxExtended) || line.Rooms.Count == 0 || outlines.Count == 0)
        {
            return (moved, []);
        }

        List<RoomRef> entered = [];
        List<RoomLineCornerJoin.AxisSpan> roomless = [];
        if (minExtended)
        {
            ClassifyTail(moved.AlongMin, line.AlongMin);
        }

        if (maxExtended)
        {
            ClassifyTail(line.AlongMax, moved.AlongMax);
        }

        return entered.Count == 0 && roomless.Count == 0
            ? (moved, [])
            : (moved with { EnteredRooms = [.. line.EnteredRooms, .. entered], RoomlessSpans = [.. line.RetainedRoomlessSpans(), .. roomless] }, entered);

        void ClassifyTail(double min, double max)
        {
            XYZ point = RoomLineCornerJoin.GetPointAt(moved.Span, (min + max) / 2);
            bool inRoom = false;
            foreach (RoomOutline outline in outlines)
            {
                if (!outline.Contains(point))
                {
                    continue;
                }

                inRoom = true;
                RoomRef room = outline.Room;
                if (line.Rooms.All(own => own.Id != room.Id)
                    && entered.All(known => known.Id != room.Id))
                {
                    entered.Add(room);
                }
            }

            if (!inRoom)
            {
                // shortcut: classify the whole tail by its midpoint; use contour intersections for partial-room tails.
                roomless.Add(moved.Span with { AlongMin = min, AlongMax = max });
            }
        }
    }

    internal static bool CanExtend(DimLine line)
        => line.IsPerimeter
            || line.Weight is BoundaryWeight.RoomHole
            or BoundaryWeight.Insulation
            or BoundaryWeight.Brickwork
            or BoundaryWeight.Auxiliary;

    private static double? GetForwardGridMaxDistance(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.RoomHole => UnitManager.MmToFoot(RoomHoleGridMaxReachMm),
        BoundaryWeight.Brickwork => UnitManager.MmToFoot(BrickworkGridMaxReachMm),
        _ => null,
    };

    internal static (DimLine Moved, List<long> Hosts) ExtendToTargets(DimLine line, ReachTargets targets, Limits limits)
    {
        (Reach min, Reach max) = FindEndTargets(line.Span, line.Weight, targets, limits);
        // Own wall hosts are never added to `hosts` for WallEnd: the line already owns them.
        if (min.Target == ReachTarget.None || max.Target == ReachTarget.None)
        {
            HashSet<long> ownHosts = [.. line.OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw)];
            Reach OrWallEnd(Reach reach, string end, double along, XYZ direction)
            {
                if (reach.Target != ReachTarget.None)
                {
                    return reach;
                }

                Reach found = FindWallEndReach(new EndRay(line.Span, along, direction), targets.Walls, ownHosts, limits);
                if (found.Target == ReachTarget.WallEnd && line.TraceId != 0)
                {
                    DimLineJournal.LogStageMessage(DimLineStyles.Extend, "#" + line.TraceId + " reach wall-end " + end + " +" + UnitManager.FootToWholeMm(found.Distance) + " mm to wall " + found.HostId);
                }

                return found;
            }

            min = OrWallEnd(min, "min", line.AlongMin, line.Span.Direction.Negate());
            max = OrWallEnd(max, "max", line.AlongMax, line.Span.Direction);
        }

        DimLine moved = line with
        {
            AlongMin = line.AlongMin - CalculateExtensionDistance(min),
            AlongMax = line.AlongMax + CalculateExtensionDistance(max),
        };
        var hosts = new List<long>();
        AddSelectedHost(min);
        AddSelectedHost(max);

        AppendCrossingWallHosts(moved.Span, targets.Walls, limits.MinHalfWidth, hosts);
        XYZ? minPoint = GetExtensionProbe(min, line.AlongMin, -1);
        XYZ? maxPoint = GetExtensionProbe(max, line.AlongMax, +1);
        if (minPoint is not null || maxPoint is not null)
        {
            AppendEndHosts(
                minPoint,
                maxPoint,
                line.IsPerimeter ? limits.PerimeterHalfSquare : limits.HalfSquare,
                targets,
                limits.MinHalfWidth,
                hosts);
        }

        return (moved, hosts);

        void AddSelectedHost(Reach reach)
        {
            if (reach.Target is ReachTarget.Grid or ReachTarget.CrossingGrid or ReachTarget.AuxiliaryWall or ReachTarget.Column
                && reach.HostId != 0 && !hosts.Contains(reach.HostId))
            {
                hosts.Add(reach.HostId);
            }
        }

        double CalculateExtensionDistance(Reach reach)
            => reach.Distance + (reach.Target == ReachTarget.Wall ? limits.PastWall : 0);

        XYZ? GetExtensionProbe(Reach reach, double along, int sign)
            => reach.Target is ReachTarget.None or ReachTarget.CrossingGrid or ReachTarget.WallEnd
                ? null
                : RoomLineCornerJoin.GetPointAt(line.Span, along + (sign * reach.Distance));
    }

    internal static (Reach Min, Reach Max) FindEndTargets(RoomLineCornerJoin.AxisSpan line, BoundaryWeight weight, ReachTargets targets, Limits limits)
    {
        var minRay = new EndRay(line, line.AlongMin, line.Direction.Negate());
        var maxRay = new EndRay(line, line.AlongMax, line.Direction);
        Reach min = FindSolidReach(minRay, targets, limits);
        Reach max = FindSolidReach(maxRay, targets, limits);
        if ((min.Target != ReachTarget.None && max.Target != ReachTarget.None)
            || targets.Grids.Count == 0
            || GetForwardGridMaxDistance(weight) is not double maxGridDistance)
        {
            return (min, max);
        }

        double? forwardGridMaxDistance = line.Length < limits.MaxReach - DistanceEpsilon
            && min.Target is not (ReachTarget.AuxiliaryWall or ReachTarget.Column)
            && max.Target is not (ReachTarget.AuxiliaryWall or ReachTarget.Column)
            ? maxGridDistance
            : null;

        return (
            min.Target == ReachTarget.None ? FindGridReach(minRay, targets.Grids, forwardGridMaxDistance) : min,
            max.Target == ReachTarget.None ? FindGridReach(maxRay, targets.Grids, forwardGridMaxDistance) : max);
    }

    // No target reached: pull the end to the end face of an own parallel wall (no further than WallMaxReach across)
    // that sticks out past it by <= PastWall; the farthest such end wins.
    private static Reach FindWallEndReach(EndRay ray, IReadOnlyList<PlanWallAxes.Axis> walls, HashSet<long> ownHosts, Limits limits)
    {
        XYZ origin = RoomLineCornerJoin.GetPointAt(ray.Line, ray.Along);
        Reach best = default;
        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (wall.HostId == 0 || !ownHosts.Contains(wall.HostId)
                || Math.Abs(PlanarMath.CrossZ(ray.Direction, wall.Direction)) > PlanWallAxes.ParallelEpsilon
                || Math.Abs(PlanarMath.CrossZ(ray.Direction, wall.Start - origin)) > limits.WallMaxReach)
            {
                continue;
            }

            Consider(wall, wall.Start);
            Consider(wall, wall.Start + (wall.Direction * wall.Length));
        }

        return best;

        void Consider(PlanWallAxes.Axis wall, XYZ end)
        {
            double distance = (end - origin).DotProduct(ray.Direction);
            // Below FaceMatchMm the end is already on the face: no pull, no float-noise sliver.
            if (distance > UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm) && distance <= limits.PastWall && distance > best.Distance)
            {
                best = new Reach(distance, ReachTarget.WallEnd, wall.HostId);
            }
        }
    }

    private static Reach FindSolidReach(EndRay ray, ReachTargets targets, Limits limits)
    {
        PlanWallAxes.AxisHit? wall = PlanWallAxes.FindNearestAxisAlongRay(ray.Line, ray.Along, ray.Direction, targets.Walls, limits.MinHalfWidth);
        Reach reach = default;
        double nearestFace = double.PositiveInfinity;
        if (wall is { } hitWall && hitWall.Distance <= limits.WallMaxReach)
        {
            double halfThickness = hitWall.Axis.HalfWidth / Math.Abs(PlanarMath.CrossZ(ray.Direction, hitWall.Axis.Direction));
            nearestFace = Math.Max(0, hitWall.Distance - halfThickness);
            reach = hitWall.Axis.IsAuxiliary
                ? new Reach(NearFaceStop(hitWall.Distance - halfThickness, halfThickness), ReachTarget.AuxiliaryWall, hitWall.HostId)
                : new Reach(hitWall.Distance, ReachTarget.Wall, hitWall.HostId);
        }

        if (targets.Columns is not { Count: > 0 } columns)
        {
            return reach;
        }

        XYZ origin = RoomLineCornerJoin.GetPointAt(ray.Line, ray.Along);
        bool alongX = Math.Abs(ray.Direction.X) > Math.Abs(ray.Direction.Y);
        XYZ axis = alongX ? XYZ.BasisY : XYZ.BasisX;
        if (!SegmentMergePredicate.ArePerpendicular(ray.Direction, axis))
        {
            return reach;
        }

        double across = Math.Abs(PlanarMath.CrossZ(ray.Direction, axis));
        foreach (ColumnCenter column in columns)
        {
            double halfWidth = alongX ? column.HalfX : column.HalfY;
            double halfLength = alongX ? column.HalfY : column.HalfX;
            if (halfWidth <= limits.MinHalfWidth || halfLength <= 0)
            {
                continue;
            }

            // Start one half-width back so the ray also sees the axis when its end is inside the column.
            double halfThickness = halfWidth / across;
            double? hit = PlanarMath.RayHitDistance(
                origin - ray.Direction * halfThickness, ray.Direction,
                column.Point - axis * halfLength, axis, 2 * halfLength,
                PlanWallAxes.ParallelEpsilon, includeOrigin: true);
            if (hit is not double distance || distance - halfThickness > limits.WallMaxReach)
            {
                continue;
            }

            double nearFace = distance - 2 * halfThickness;
            if (Math.Max(0, nearFace) <= nearestFace)
            {
                nearestFace = Math.Max(0, nearFace);
                reach = new Reach(NearFaceStop(nearFace, halfThickness), ReachTarget.Column, column.HostId);
            }
        }

        return reach;

        static double NearFaceStop(double nearFace, double halfThickness)
        {
            double margin = Math.Min(UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm), halfThickness * 0.5);
            return Math.Max(0, nearFace + margin);
        }
    }

    private static Reach FindGridReach(EndRay ray, IReadOnlyList<PlanWallAxes.Axis> grids, double? forwardGridMaxDistance)
    {
        PlanWallAxes.AxisHit? forwardGrid = null;
        if (forwardGridMaxDistance is double maxDistance
            && PlanWallAxes.FindNearestAxisAlongRay(ray.Line, ray.Along, ray.Direction, grids) is { } candidate
            && candidate.Distance <= maxDistance + DistanceEpsilon)
        {
            forwardGrid = candidate;
        }

        PlanWallAxes.AxisHit? crossing = PlanWallAxes.FindNearestAxisAlongRay(ray.Line, ray.Along, ray.Direction.Negate(), grids);
        if (crossing is { } hitCrossing
            && hitCrossing.Distance <= ray.Line.Length + DistanceEpsilon
            && (forwardGrid is null || hitCrossing.Distance < forwardGrid.Value.Distance - DistanceEpsilon))
        {
            return new Reach(0, ReachTarget.CrossingGrid, hitCrossing.HostId);
        }

        if (forwardGrid is { } hitGrid)
        {
            return new Reach(hitGrid.Distance, ReachTarget.Grid, hitGrid.HostId);
        }

        return default;
    }

    internal static void AppendEndHosts(
        XYZ? minEnd,
        XYZ? maxEnd,
        double halfSize,
        ReachTargets targets,
        double minWallHalfWidth,
        List<long> hosts)
    {
        foreach (PlanWallAxes.Axis wall in targets.Walls)
        {
            if (wall.HalfWidth > minWallHalfWidth)
            {
                TryAddReachHost(wall);
            }
        }

        void TryAddReachHost(PlanWallAxes.Axis axis)
        {
            if (axis.HostId != 0
                && !hosts.Contains(axis.HostId)
                && ((minEnd is not null && OverlapsSquare(axis, minEnd, halfSize))
                    || (maxEnd is not null && OverlapsSquare(axis, maxEnd, halfSize))))
            {
                hosts.Add(axis.HostId);
            }
        }
    }

    internal static void AppendCrossingWallHosts(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        double minWallHalfWidth,
        List<long> hosts)
    {
        XYZ origin = RoomLineCornerJoin.GetPointAt(line, line.AlongMin);
        double length = line.Length;

        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (wall.HostId == 0 || wall.HalfWidth <= minWallHalfWidth || hosts.Contains(wall.HostId))
            {
                continue;
            }

            if (!SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction))
            {
                continue;
            }

            if (PlanarMath.RayHitDistance(
                    origin,
                    line.Direction,
                    wall.Start,
                    wall.Direction,
                    wall.Length,
                    PlanWallAxes.ParallelEpsilon,
                    wall.HalfWidth,
                    includeOrigin: true) is double distance
                && distance <= length)
            {
                hosts.Add(wall.HostId);
            }
        }
    }

    private static bool OverlapsSquare(PlanWallAxes.Axis axis, XYZ squareCenter, double halfSize)
    {
        if (axis.Length <= DistanceEpsilon)
        {
            return false;
        }

        XYZ dir = axis.Direction;
        XYZ perp = new(-dir.Y, dir.X, 0);
        double halfAlong = (axis.Length * 0.5) + axis.HalfWidth;
        XYZ center = axis.Start + (dir * (axis.Length * 0.5));
        return !IsSeparatedByWall(dir) && !IsSeparatedByWall(perp) && !IsSeparatedByWall(XYZ.BasisX) && !IsSeparatedByWall(XYZ.BasisY);

        bool IsSeparatedByWall(XYZ probe)
        {
            double wallRadius = (Math.Abs(probe.DotProduct(dir)) * halfAlong) + (Math.Abs(probe.DotProduct(perp)) * axis.HalfWidth);
            double squareRadius = (Math.Abs(probe.X) + Math.Abs(probe.Y)) * halfSize;
            double distance = Math.Abs(((center.X - squareCenter.X) * probe.X) + ((center.Y - squareCenter.Y) * probe.Y));
            return distance > wallRadius + squareRadius;
        }
    }
}
