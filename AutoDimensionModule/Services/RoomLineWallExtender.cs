using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 2c.6: каждый конец цепочки продлевается вдоль своей оси до ближней грани первой
/// перпендикулярной стены — без ограничения по расстоянию. Стены на пути нет —
/// конец получает <see cref="DimensionThresholds.EndpointGapMm"/> (прежнее поведение 2d).
/// </summary>
public static class RoomLineWallExtender
{
    private const double ParallelEpsilon = 1e-9;

    private static readonly double _fallbackGap = UnitManager.MmToFoot(DimensionThresholds.EndpointGapMm);

    /// <summary>Продлевает оба конца каждой цепочки; порядок и состав цепочек не меняются.</summary>
    public static List<RoomLine> Extend(IReadOnlyList<RoomLine> chains, IEnumerable<Element> elements, ILogger? logger = null)
    {
        List<WallAxis> axes = CollectWallAxes(elements);
        var extended = new List<RoomLine>(chains.Count);
        int hits = 0;

        foreach (RoomLine chain in chains)
        {
            double minReach = ResolveReach(chain, chain.AlongMin, chain.Direction.Negate(), axes, ref hits);
            double maxReach = ResolveReach(chain, chain.AlongMax, chain.Direction, axes, ref hits);

            extended.Add(chain with
            {
                AlongMin = chain.AlongMin - minReach,
                AlongMax = chain.AlongMax + maxReach,
            });
        }

        logger?.LogInformation(
            "Шаг 2c.6: концов дотянуто до стены {Hits} из {Total} (остальные — запас {GapMm:F0} мм)",
            hits,
            chains.Count * 2,
            DimensionThresholds.EndpointGapMm);

        return extended;
    }

    /// <summary>
    /// Насколько продлить конец: до ближней грани ближайшей перпендикулярной стены,
    /// иначе <see cref="DimensionThresholds.EndpointGapMm"/>. Конец уже у стены — 0 (не укорачиваем).
    /// </summary>
    private static double ResolveReach(RoomLine chain, double along, XYZ rayDirection, List<WallAxis> axes, ref int hits)
    {
        XYZ origin = (chain.Direction * along) + (chain.InwardNormal * chain.MergedPerpOffset);
        TopologyPoint rayOrigin = ToTopologyPoint(origin);
        TopologyPoint rayDir = ToTopologyPoint(rayDirection);

        double? nearest = null;
        double halfWidth = 0;

        foreach (WallAxis axis in axes)
        {
            if (!VectorHelper.IsPerpendicular(rayDirection, axis.Direction))
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDir,
                ToTopologyPoint(axis.Start),
                ToTopologyPoint(axis.Direction),
                axis.Length,
                ParallelEpsilon);

            if (distance is not null && (nearest is null || distance < nearest))
            {
                nearest = distance;
                halfWidth = axis.HalfWidth;
            }
        }

        if (nearest is null)
        {
            return _fallbackGap;
        }

        hits++;

        // Целимся в ближнюю грань, а не в ось стены; конец уже за гранью → не двигаем.
        return Math.Max(0, nearest.Value - halfWidth);
    }

    private static List<WallAxis> CollectWallAxes(IEnumerable<Element> elements)
    {
        var axes = new List<WallAxis>();

        foreach (Element element in elements)
        {
            // Curtain wall не отдаёт Wall.Width (см. RoomBoundingFilter); дуговые оси — backlog P1.
            if (element is not Wall wall
                || wall.WallType?.Kind == WallKind.Curtain
                || wall.Location is not LocationCurve { Curve: Line axis })
            {
                continue;
            }

            XYZ start = axis.GetEndPoint(0);
            XYZ delta = axis.GetEndPoint(1) - start;
            var planarDelta = new XYZ(delta.X, delta.Y, 0);

            if (planarDelta.IsZeroLength())
            {
                continue;
            }

            axes.Add(new WallAxis(start, planarDelta.Normalize(), planarDelta.GetLength(), wall.Width / 2.0));
        }

        return axes;
    }

    private static TopologyPoint ToTopologyPoint(XYZ vector) => new(vector.X, vector.Y);

    private readonly record struct WallAxis(XYZ Start, XYZ Direction, double Length, double HalfWidth);
}
