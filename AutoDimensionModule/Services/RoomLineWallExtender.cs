using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private const double ParallelEpsilon = 1e-9;
    private static readonly double RoomHoleReachMaxFt = UnitManager.MmToFoot(DimensionThresholds.RoomHoleWallReachMaxMm);
    private static readonly double WallReachMaxFt = UnitManager.MmToFoot(DimensionThresholds.WallReachMaxMm);

    // Стадия 07: единственный отсев по длине/весу (бывший 6.1, теперь последним из трёх мест отсева
    // конвейера) — сразу здесь, до попытки дотянуть, одним проходом с дотягиванием до стены.
    // Короткая линия отбрасывается сразу, без луча: дотягивать заведомо отбракованную не нужно.
    public static List<RoomLine> Extend(IReadOnlyList<RoomLine> lines, View view, DimLog log)
    {
        List<AxisTarget> axes = CollectWallAxes(view);
        var extended = new List<RoomLine>(lines.Count);
        int hits = 0;
        int filteredShort = 0;

        foreach (RoomLine line in lines)
        {
            if (!MeetsMinLength(line))
            {
                filteredShort++;
                continue;
            }

            double minReach = ResolveReach(line, line.AlongMin, line.Direction.Negate(), axes);
            double maxReach = ResolveReach(line, line.AlongMax, line.Direction, axes);

            if (minReach > 0)
            {
                hits++;
            }

            if (maxReach > 0)
            {
                hits++;
            }

            extended.Add(line with
            {
                AlongMin = line.AlongMin - minReach,
                AlongMax = line.AlongMax + maxReach,
            });
        }

        log.Dbg(
            "room-линии: коротких по весу {Short}, концов дотянуто до стены {Hits} из {Total} (остальные без продления)",
            filteredShort,
            hits,
            (lines.Count - filteredShort) * 2);

        return extended;
    }

    // Отсев по длине/весу (бывший 6.1): длина линии против порога её веса. Отдельный
    // именованный метод, чтобы отсев не терялся инлайн-условием внутри цикла дотягивания.
    private static bool MeetsMinLength(RoomLine line) =>
        (int)UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin) >= DimensionThresholds.MinLengthMmForWeight(line.Weight);

    private static double ResolveReach(RoomLine line, double along, TopologyPoint rayDirection, List<AxisTarget> axes)
    {
        TopologyPoint rayOrigin = (line.Direction * along) + (line.Perpendicular * line.PerpOffset);
        // rayDirection не меняется по axes — ToXyz (аллокация XYZ) считаем один раз, а не на каждую ось.
        XYZ rayDirectionXyz = TopologyXyz.ToXyz(rayDirection);

        double? nearest = null;
        double halfWidth = 0;

        foreach (AxisTarget axis in axes)
        {
            if (!VectorHelper.IsPerpendicular(rayDirectionXyz, axis.Direction))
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
                halfWidth = axis.HalfWidth;
            }
        }

        double? wallFaceDistance = nearest is null ? null : Math.Max(0, nearest.Value - halfWidth);
        double maxReach = line.Weight == BoundaryWeight.RoomHole
            ? RoomHoleReachMaxFt
            : Math.Min(line.AlongMax - line.AlongMin, WallReachMaxFt);

        // Целимся в ближнюю грань, а не в ось стены; конец уже за гранью → не двигаем.
        // reach > 0 — попадание, счётчик дотянутых концов ведёт вызывающий.
        return RoomLineExtensionPolicy.ResolveWallReach(wallFaceDistance, maxReach);
    }

    // Общая для шага 7 и ray-fallback привязки (шаг 2.5) коллекция осей стен активного вида.
    // Тесселяция вместо ветвления Line/Arc — единый путь без спецкейса для дуговых стен.
    internal static List<AxisTarget> CollectWallAxes(View view)
    {
        var axes = new List<AxisTarget>();
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Walls)
                     .WhereElementIsNotElementType())
        {
            // Curtain wall не отдаёт Wall.Width (см. RoomBoundingFilter).
            if (element is not Wall wall
                || wall.WallType?.Kind == WallKind.Curtain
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

