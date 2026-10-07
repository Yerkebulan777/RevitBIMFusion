using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Куда дотягивание (08) тянет концы линии и какие стены берёт в Id. Чистая геометрия: отдельно от сбора осей.
internal static class RoomLineReach
{
    // Id стен, которые дотягивание записало бы линии, но сама линия остаётся на месте. Шаг 07 берёт их заранее:
    // победитель малого помещения не остаётся без Id после снятия параллельных стен. Оси Grid не нужны: у стены приоритет.
    internal static List<long> Hosts(DimLine line, IReadOnlyList<RoomHoleGridReach.Axis> wallAxes)
        => Reaches(line)
            ? Resolve(line, new RoomHoleGridReach.HoleTargets([], wallAxes), wallAxes, Limits.Current()).Hosts
            : [];

    internal static bool Reaches(DimLine line)
        => line.Weight is BoundaryWeight.RoomHole
            or BoundaryWeight.Insulation
            or BoundaryWeight.Brickwork
            or BoundaryWeight.Auxiliary;

    internal readonly record struct Limits(double MinHalfWidth, double MaxReach, double WallMaxReach, double PastWall, double HalfSquare)
    {
        public static Limits Current() => new(
            UnitManager.MmToFoot(DimensionThresholds.ReachMinWidthMm) / 2.0,
            UnitManager.MmToFoot(DimensionThresholds.ReachMaxMm),
            UnitManager.MmToFoot(DimensionThresholds.ReachToWallMaxMm),
            UnitManager.MmToFoot(DimensionThresholds.ReachPastWallMm),
            UnitManager.MmToFoot(DimensionThresholds.ElementSearchMm) * 0.5);
    }

    internal static (DimLine Moved, List<long> Hosts) Resolve(
        DimLine line,
        RoomHoleGridReach.HoleTargets targets,
        IReadOnlyList<RoomHoleGridReach.Axis> wallAxes,
        Limits limits)
    {
        (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
            line.Span,
            targets,
            limits.MinHalfWidth,
            limits.MaxReach,
            limits.WallMaxReach);
        DimLine moved = line with
        {
            AlongMin = line.AlongMin - Shift(min),
            AlongMax = line.AlongMax + Shift(max),
        };
        var hosts = new List<long>();
        RoomHoleGridReach.AppendCrossingWallHosts(moved.Span, wallAxes, limits.MinHalfWidth, hosts);
        XYZ? minPoint = Probe(min, line.AlongMin, -1);
        XYZ? maxPoint = Probe(max, line.AlongMax, +1);
        if (minPoint is not null || maxPoint is not null)
        {
            RoomHoleGridReach.AppendEndHosts(
                (minPoint ?? maxPoint)!,
                (maxPoint ?? minPoint)!,
                limits.HalfSquare,
                targets,
                limits.MinHalfWidth,
                hosts);
        }

        return (moved, hosts);

        double Shift(RoomHoleGridReach.Reach reach)
            => reach.Distance + (reach.Target == RoomHoleGridReach.ReachTarget.Wall ? limits.PastWall : 0);

        XYZ? Probe(RoomHoleGridReach.Reach reach, double along, int sign)
            => reach.Target == RoomHoleGridReach.ReachTarget.None
                ? null
                : RoomLineCornerJoin.PointAt(line.Span, along + (sign * reach.Distance));
    }
}
