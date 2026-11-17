using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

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

    internal readonly record struct ReachTargets(IReadOnlyList<PlanWallAxes.Axis> Grids, IReadOnlyList<PlanWallAxes.Axis> Walls);

    internal enum ReachTarget
    {
        None = 0,
        Grid,
        Wall,
        CrossingGrid,
    }

    internal readonly record struct Reach(double Distance, ReachTarget Target, long HostId = 0);

    private readonly record struct EndRay(RoomLineCornerJoin.AxisSpan Line, BoundaryWeight Weight, double Along, XYZ Direction);

    internal static (DimLine Line, IReadOnlyList<RoomRef> Entered) WithEnteredRooms(DimLine line, DimLine moved, IReadOnlyList<RoomOutline> outlines)
    {
        if (line.Rooms.Count == 0 || outlines.Count == 0)
        {
            return (moved, []);
        }

        List<RoomRef> entered = [];
        List<RoomLineCornerJoin.AxisSpan> roomless = [];
        foreach (double along in EnumerateExtensionMidpoints(line, moved))
        {
            XYZ point = RoomLineCornerJoin.GetPointAt(moved.Span, along);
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
                double min = along < line.AlongMin ? moved.AlongMin : line.AlongMax;
                double max = along < line.AlongMin ? line.AlongMin : moved.AlongMax;
                roomless.Add(moved.Span with { AlongMin = min, AlongMax = max });
            }
        }

        return entered.Count == 0 && roomless.Count == 0
            ? (moved, [])
            : (moved with { EnteredRooms = [.. line.EnteredRooms, .. entered], RoomlessSpans = [.. line.RetainedRoomlessSpans(), .. roomless] }, entered);
    }

    private static IEnumerable<double> EnumerateExtensionMidpoints(DimLine line, DimLine moved)
    {
        if (moved.AlongMin < line.AlongMin)
        {
            yield return (moved.AlongMin + line.AlongMin) / 2;
        }

        if (moved.AlongMax > line.AlongMax)
        {
            yield return (line.AlongMax + moved.AlongMax) / 2;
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
        DimLine moved = line with
        {
            AlongMin = line.AlongMin - CalculateExtensionDistance(min),
            AlongMax = line.AlongMax + CalculateExtensionDistance(max),
        };
        var hosts = new List<long>();
        if (min.Target == ReachTarget.CrossingGrid && min.HostId != 0)
        {
            hosts.Add(min.HostId);
        }

        if (max.Target == ReachTarget.CrossingGrid && max.HostId != 0 && !hosts.Contains(max.HostId))
        {
            hosts.Add(max.HostId);
        }

        AppendCrossingWallHosts(moved.Span, targets.Walls, limits.MinHalfWidth, hosts);
        XYZ? minPoint = GetExtensionProbe(min, line.AlongMin, -1);
        XYZ? maxPoint = GetExtensionProbe(max, line.AlongMax, +1);
        if (minPoint is not null || maxPoint is not null)
        {
            AppendEndHosts(
                (minPoint ?? maxPoint)!,
                (maxPoint ?? minPoint)!,
                line.IsPerimeter ? limits.PerimeterHalfSquare : limits.HalfSquare,
                targets,
                limits.MinHalfWidth,
                hosts);
        }

        return (moved, hosts);

        double CalculateExtensionDistance(Reach reach)
            => reach.Distance + (reach.Target == ReachTarget.Wall ? limits.PastWall : 0);

        XYZ? GetExtensionProbe(Reach reach, double along, int sign)
            => reach.Target is ReachTarget.None or ReachTarget.CrossingGrid
                ? null
                : RoomLineCornerJoin.GetPointAt(line.Span, along + (sign * reach.Distance));
    }

    internal static (Reach Min, Reach Max) FindEndTargets(RoomLineCornerJoin.AxisSpan line, BoundaryWeight weight, ReachTargets targets, Limits limits)
    {
        Reach min = FindWallOrGridReach(new EndRay(line, weight, line.AlongMin, line.Direction.Negate()), targets, limits);
        Reach max = FindWallOrGridReach(new EndRay(line, weight, line.AlongMax, line.Direction), targets, limits);
        return (min, max);
    }

    private static Reach FindWallOrGridReach(EndRay ray, ReachTargets targets, Limits limits)
    {
        PlanWallAxes.AxisHit? wall = PlanWallAxes.FindNearestAxisAlongRay(ray.Line, ray.Along, ray.Direction, targets.Walls, limits.MinHalfWidth, padEnds: true, includeOrigin: true);
        if (wall is { } hitWall && hitWall.Distance <= limits.WallMaxReach)
        {
            return new Reach(hitWall.Distance, ReachTarget.Wall, hitWall.HostId);
        }

        if (GetForwardGridMaxDistance(ray.Weight) is not double maxGridDistance)
        {
            return new Reach(0, ReachTarget.None);
        }

        // the forward grid axis is only taken for lines shorter than ReachMaxMm; long lines keep their ends.
        PlanWallAxes.AxisHit? forwardGrid = ray.Line.Length < limits.MaxReach - DistanceEpsilon
            ? PlanWallAxes.FindNearestAxisAlongRay(ray.Line, ray.Along, ray.Direction, targets.Grids, minHalfWidth: null, padEnds: true, includeOrigin: true)
            : null;
        if (forwardGrid is { } candidate && candidate.Distance > maxGridDistance + DistanceEpsilon)
        {
            forwardGrid = null;
        }

        PlanWallAxes.AxisHit? crossing = PlanWallAxes.FindNearestAxisAlongRay(ray.Line, ray.Along, ray.Direction.Negate(), targets.Grids, minHalfWidth: null, padEnds: true, includeOrigin: true);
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

        return new Reach(0, ReachTarget.None);
    }

    internal static void AppendEndHosts(
        XYZ minEnd,
        XYZ maxEnd,
        double halfSize,
        ReachTargets targets,
        double minWallHalfWidth,
        List<long> hosts)
    {
        foreach (PlanWallAxes.Axis wall in targets.Walls)
        {
            if (wall.HalfWidth >= minWallHalfWidth)
            {
                TryAddReachHost(wall);
            }
        }

        foreach (PlanWallAxes.Axis grid in targets.Grids)
        {
            TryAddReachHost(grid);
        }

        void TryAddReachHost(PlanWallAxes.Axis axis)
        {
            if (axis.HostId != 0
                && !hosts.Contains(axis.HostId)
                && (OverlapsSquare(axis, minEnd, halfSize) || OverlapsSquare(axis, maxEnd, halfSize)))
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
            if (wall.HostId == 0 || wall.HalfWidth < minWallHalfWidth || hosts.Contains(wall.HostId))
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
        if (axis.Length <= 1e-9)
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
