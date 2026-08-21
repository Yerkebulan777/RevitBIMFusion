using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private const double ParallelEpsilon = 1e-9;
    private static readonly double GridPriorityFt = UnitManager.MmToFoot(DimensionThresholds.RoomHoleGridPriorityMm);
    private static readonly double MinHalfWidthFt = UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallOnMinWidthMm) / 2.0;

    // Стадия 05 — до общего merge (шаг 6): единственный отсев по длине/весу (бывший 6.1, второе
    // место отсева конвейера после <25 мм на шаге 2) — сразу здесь, до попытки дотянуть, одним
    // проходом с дотягиванием до стены. Invisible отсеивается всегда — в merge таких линий нет.
    // Короткая линия отбрасывается сразу, без луча: дотягивать заведомо отбракованную не нужно.
    // RoomHole дотягивается не до стены, а по правилам Grid-приоритета — как победитель hole-пары (шаг 7).
    public static List<RoomLine> Extend(IReadOnlyList<RoomLine> lines, View view, DimLog log)
    {
        List<AxisTarget> axes = CollectWallAxes(view);
        RoomHoleGridReach.HoleTargets? holeTargets = null;
        var extended = new List<RoomLine>(lines.Count);

        foreach (RoomLine line in lines)
        {
            if (!MeetsMinLength(line))
            {
                log.Logger?.LogDebug("room-drop short: {Reason}, ids {Ids}", FormatShortReason(line), FormatShortIds(line));
                continue;
            }

            bool hole = line.Weight == BoundaryWeight.RoomHole;
            (double minReach, double maxReach) = hole
                ? ResolveHoleReach(
                    line,
                    holeTargets ??= new RoomHoleGridReach.HoleTargets(
                        RoomHoleTargetCollector.CollectGridAxes(view),
                        RoomHoleTargetCollector.CollectThickWallAxes(view)))
                : ResolveWallReach(line, axes);

            extended.Add(line with
            {
                AlongMin = line.AlongMin - minReach,
                AlongMax = line.AlongMax + maxReach,
            });
        }

        return extended;
    }

    // Отсев по длине/весу (бывший 6.1): длина линии против порога её веса. Отдельный
    // именованный метод, чтобы отсев не терялся инлайн-условием внутри цикла дотягивания.
    private static bool MeetsMinLength(RoomLine line) =>
        (int)UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin) >= line.Weight.MinLengthMmForWeight();

    private static string FormatShortReason(RoomLine line)
    {
        int lengthMm = (int)UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
        double minMm = line.Weight.MinLengthMmForWeight();
        return double.IsPositiveInfinity(minMm)
            ? $"{line.Weight} always"
            : $"{line.Weight} {lengthMm} mm < {(int)minMm} mm";
    }

    private static string FormatShortIds(RoomLine line)
    {
        var ids = new SortedSet<long>();
        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (segment.BoundaryElementId == ElementId.InvalidElementId)
            {
                continue;
            }

            _ = ids.Add(TopologyXyz.GetRawElementId(segment.BoundaryElementId));
        }

        return ids.Count == 0 ? "-" : string.Join("/", ids);
    }

    // RoomHole: строго перпендикулярная Grid уже пересекает линию → концы не трогаем; иначе цель
    // выбирает RoomHoleGridReach — Grid первична (в пределах порога), стена ≥ 100 мм — fallback.
    private static (double MinReach, double MaxReach) ResolveHoleReach(RoomLine line, RoomHoleGridReach.HoleTargets targets)
    {
        RoomLineCornerJoin.AxisSpan span = new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);

        if (RoomHoleGridReach.CrossesPerpendicularGrid(span, targets))
        {
            return (0, 0);
        }

        return (
            RoomHoleGridReach.ResolveReach(span, span.AlongMin, line.Direction.Negate(), targets, GridPriorityFt).Distance,
            RoomHoleGridReach.ResolveReach(span, span.AlongMax, line.Direction, targets, GridPriorityFt).Distance);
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
                || Math.Abs(rayDirectionXyz.DotProduct(axis.Direction)) >= RoomLineAngleTolerance.MergePairParallelSin)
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

    // Общая для шага 7 и ray-fallback привязки (шаг 2.5) коллекция осей стен активного вида.
    // Тесселяция вместо ветвления Line/Arc — единый путь без спецкейса для дуговых стен.
    // Толщину коллектор не фильтрует: дотяг шага 5 отбирает стены ≥ 100 мм сам (MinHalfWidthFt),
    // ray-fallback 2.5 ищет грань любой стены.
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

