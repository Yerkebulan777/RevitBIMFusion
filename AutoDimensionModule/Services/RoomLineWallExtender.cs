using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;

namespace AutoDimensionModule.Services;

internal static class RoomLineWallExtender
{
    private const double ParallelEpsilon = 1e-9;
    private static readonly double RoomHoleReachMaxFt = UnitManager.MmToFoot(DimensionThresholds.RoomHoleWallReachMaxMm);
    private static readonly double WallReachMaxFt = UnitManager.MmToFoot(DimensionThresholds.WallReachMaxMm);

    // Стадия 07: единственный отсев по длине/весу (бывший 6.1, теперь последним из трёх мест отсева
    // конвейера) — сразу здесь, до попытки дотянуть, одним проходом с дотягиванием до стены.
    // Короткая линия отбрасывается сразу, без луча: дотягивать заведомо отбракованную не нужно.
    public static List<RoomLine> Extend(IReadOnlyList<RoomLine> lines, View view, ILogger? logger = null)
    {
        List<AxisTarget> axes = CollectWallAxes(view);
        var extended = new List<RoomLine>(lines.Count);
        int hits = 0;
        int filteredShort = 0;
        var shortIds = new StringBuilder();
        StringBuilder? openEnds = logger is null ? null : new();
        int openCount = 0;

        foreach (RoomLine line in lines)
        {
            if (!TryGetLengthMm(line, out int lengthMm))
            {
                filteredShort++;
                RoomLineLog.AppendLineIds(shortIds, line);
                continue;
            }

            double minReach = ResolveReach(line, line.AlongMin, line.Direction.Negate(), axes, ref hits);
            double maxReach = ResolveReach(line, line.AlongMax, line.Direction, axes, ref hits);

            if (minReach == 0 && openEnds is not null)
            {
                AppendOpenEnd(openEnds, line, lengthMm, "min");
                openCount++;
            }

            if (maxReach == 0 && openEnds is not null)
            {
                AppendOpenEnd(openEnds, line, lengthMm, "max");
                openCount++;
            }

            extended.Add(line with
            {
                AlongMin = line.AlongMin - minReach,
                AlongMax = line.AlongMax + maxReach,
            });
        }

        logger?.LogDebug(
            "room-линии: коротких по весу {Short}, концов дотянуто до стены {Hits} из {Total} (остальные без продления)",
            filteredShort,
            hits,
            (lines.Count - filteredShort) * 2);
        RoomLineLog.LogIds(logger, "room-drop short", filteredShort, shortIds);

        if (openEnds is { Length: > 0 })
        {
            logger!.LogDebug("room-open-ends {Count}: [{Ends}]", openCount, openEnds);
        }

        return extended;
    }

    // Третье место отсева конвейера (бывший 6.1): длина линии против порога её веса. Отдельный
    // именованный метод — та же роль, что у RoomBoundaryCollector.CullLongInvisibleWalls на шаге 3,
    // чтобы отсев не терялся инлайн-условием внутри цикла дотягивания.
    private static bool TryGetLengthMm(RoomLine line, out int lengthMm)
    {
        lengthMm = (int)UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin);
        return lengthMm >= DimensionThresholds.MinLengthMmForWeight(line.Weight);
    }

    private static void AppendOpenEnd(StringBuilder openEnds, RoomLine line, int lengthMm, string side)
    {
        if (openEnds.Length > 0)
        {
            _ = openEnds.Append(", ");
        }

        _ = openEnds.Append(GetRawElementId(line.Dominant.BoundaryElementId))
            .Append(" (").Append(lengthMm).Append(" mm, ").Append(side).Append(')');
    }

    private static double ResolveReach(RoomLine line, double along, TopologyPoint rayDirection, List<AxisTarget> axes, ref int hits)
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
        double reach = RoomLineExtensionPolicy.ResolveWallReach(wallFaceDistance, maxReach);

        if (reach == 0)
        {
            return 0;
        }

        hits++;

        // Целимся в ближнюю грань, а не в ось стены; конец уже за гранью → не двигаем.
        return reach;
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

    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif
}
