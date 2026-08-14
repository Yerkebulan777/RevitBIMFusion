using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// IFC-петля → закрытие разрывов (угол всегда, иначе вставка / середина) → список Curve.
// BoundaryElementId решается уже по закрытым кривым.
internal static class RoomIfcLoopCloser
{
    private static readonly double GapLimitFt = UnitManager.MmToFoot(DimensionThresholds.IfcLoopGapMm);
    private static readonly double ConnectedFt = UnitManager.MmToFoot(1.0);
    private static readonly double CollinearPerpFt = UnitManager.MmToFoot(DimensionThresholds.IfcLoopCollinearPerpMm);
    private static readonly double ParallelSin =
        Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);

    private const double IntersectionEpsilon = 1e-9;

    internal static List<Curve> Close(CurveLoop loop, ref int inserted, ref int corners, ref int collinear)
    {
        var source = new List<Curve>();
        foreach (Curve curve in loop)
        {
            source.Add(curve);
        }

        if (source.Count == 0)
        {
            return source;
        }

        var segments = new List<PlanarSegment>(source.Count);
        foreach (Curve curve in source)
        {
            segments.Add(new PlanarSegment(
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(0)),
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(1))));
        }

        LoopGapCloseResult closed = LoopGapCloser.Close(
            segments,
            GapLimitFt,
            ConnectedFt,
            ParallelSin,
            CollinearPerpFt,
            IntersectionEpsilon);

        inserted += closed.Inserted;
        corners += closed.Corners;
        collinear += closed.Collinear;

        if (closed.Inserted == 0 && closed.Corners == 0 && closed.Collinear == 0)
        {
            return source;
        }

        double z = source[0].GetEndPoint(0).Z;
        var result = new List<Curve>(closed.Segments.Count);

        foreach (PlanarSegment segment in closed.Segments)
        {
            result.Add(Line.CreateBound(
                TopologyXyz.ToXyz(segment.Start, z),
                TopologyXyz.ToXyz(segment.End, z)));
        }

        return result;
    }
}
