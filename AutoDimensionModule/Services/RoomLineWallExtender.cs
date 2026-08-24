using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private const double ParallelEpsilon = 1e-9;
    private static readonly double GridPriorityFt = UnitManager.MmToFoot(DimensionThresholds.RoomHoleGridPriorityMm);
    private static readonly double MinHalfWidthFt = UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallOnMinWidthMm) / 2.0;

    // Стадия 03 — до общего merge (шаг 6): дотягивание концов до стены/Grid. Отсев по длине/весу —
    // стадия 07, после геометрического фильтра. Короткие и Invisible дотягиваются: судят уже
    // итоговую длину после merge и дублей. RoomHole — по правилам Grid-приоритета шага 7.
    public static List<RoomLine> Extend(IReadOnlyList<RoomLine> lines, View view)
    {
        List<AxisTarget> axes = CollectWallAxes(view);
        RoomHoleGridReach.HoleTargets? holeTargets = null;
        var extended = new List<RoomLine>(lines.Count);

        foreach (RoomLine line in lines)
        {
            double minReach;
            double maxReach;
            if (line.Weight == BoundaryWeight.RoomHole)
            {
                (RoomHoleGridReach.Reach min, RoomHoleGridReach.Reach max) = RoomHoleGridReach.ResolveEnds(
                    new RoomLineCornerJoin.AxisSpan(
                        line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset),
                    holeTargets ??= new RoomHoleGridReach.HoleTargets(
                        RoomHoleTargetCollector.CollectGridAxes(view),
                        RoomHoleTargetCollector.CollectThickWallAxes(view)),
                    GridPriorityFt);
                minReach = min.Distance;
                maxReach = max.Distance;
            }
            else
            {
                (minReach, maxReach) = ResolveWallReach(line, axes);
            }

            extended.Add(line with
            {
                AlongMin = line.AlongMin - minReach,
                AlongMax = line.AlongMax + maxReach,
            });
        }

        return extended;
    }

    private static (double MinReach, double MaxReach) ResolveWallReach(RoomLine line, List<AxisTarget> axes) =>
        (ResolveWallEnd(line, line.AlongMin, line.Direction.Negate(), axes),
            ResolveWallEnd(line, line.AlongMax, line.Direction, axes));

    private static double ResolveWallEnd(RoomLine line, double along, TopologyPoint rayDirection, List<AxisTarget> axes)
    {
        TopologyPoint rayOrigin = (line.Direction * along) + (line.Perpendicular * line.PerpOffset);
        // rayDirection не меняется по axes — ToXyz (аллокация XYZ) считаем один раз, а не на каждую ось.
        XYZ rayDirectionXyz = TopologyXyz.ToXyz(rayDirection);

        double? nearest = null;

        foreach (AxisTarget axis in axes)
        {
            if (axis.HalfWidth < MinHalfWidthFt
                || !VectorHelper.IsPerpendicular(rayDirectionXyz, axis.Direction))
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDirection,
                TopologyXyz.ToTopologyPoint(axis.Start),
                TopologyXyz.ToTopologyPoint(axis.Direction),
                axis.Length,
                ParallelEpsilon);

            if (distance is not null && (nearest is null || distance < nearest))
            {
                nearest = distance;
            }
        }

        // Порог дотяга — доля длины самой линии (L/2): длинная линия не тянется дальше половины себя.
        double maxReach = (line.AlongMax - line.AlongMin) * DimensionThresholds.WallReachLengthFactor;

        // Цель — ось стены, а не грань; конец уже за осью — луч мимо, конец не двигаем.
        // reach > 0 — попадание, счётчик дотянутых концов ведёт вызывающий.
        return nearest is { } axisDistance && axisDistance <= maxReach ? axisDistance : 0;
    }

    // Общая для шага 3 (дотяг) и шага 7 (Id размеров) коллекция осей стен активного вида.
    // Тесселяция вместо ветвления Line/Arc — единый путь без спецкейса для дуговых стен.
    // Толщину коллектор не фильтрует: дотяг шага 5 отбирает стены ≥ 100 мм сам (MinHalfWidthFt),
    // CollectWallAxes тесселирует любую LocationCurve: прямая — одна ось, дуговая — несколько.
    // Фильтр толщины — на стороне дотяга; коллектор общий с Id размеров шага 7.
    internal static List<AxisTarget> CollectWallAxes(View view)
    {
        var axes = new List<AxisTarget>();
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Walls)
                     .WhereElementIsNotElementType())
        {
            // Curtain wall не отдаёт Wall.Width (см. BoundaryWeightResolver.IsCurtain).
            if (element is not Wall wall
                || BoundaryWeightResolver.IsCurtain(wall)
                || wall.Location is not LocationCurve { Curve: Curve curve })
            {
                continue;
            }

            double halfWidth = wall.Width / 2.0;

            foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(curve, shortCurveTolerance))
            {
                if (AxisTarget.TryCreate(Line.CreateBound(start, end), halfWidth, wall.Id, out AxisTarget target))
                {
                    axes.Add(target);
                }
            }
        }

        return axes;
    }
}

