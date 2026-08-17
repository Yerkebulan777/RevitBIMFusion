using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;


internal static class RoomIfcLoopCloser
{
    private const double IntersectionEpsilon = 1e-7;
    private static readonly double _connectedFt = UnitManager.MmToFoot(0.5);
    private static readonly double _gapLimitFt = UnitManager.MmToFoot(DimensionThresholds.IfcLoopGapMm);
    private static readonly double _collinearPerpFt = UnitManager.MmToFoot(DimensionThresholds.IfcLoopCollinearPerpMm);
    private static readonly double _parallelSin = Math.Sin(DimensionThresholds.ContourParallelToleranceDeg * Math.PI / 180.0);


    internal static (List<Curve> Curves, int Inserted, int Corners, int Collinear) Close(CurveLoop loop)
    {
        var source = new List<Curve>();
        foreach (Curve curve in loop)
        {
            source.Add(curve);
        }

        if (source.Count == 0)
        {
            return (source, 0, 0, 0);
        }

        var segments = new List<PlanarSegment>(source.Count);

        foreach (Curve curve in source)
        {
            segments.Add(new PlanarSegment(
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(0)),
                TopologyXyz.ToTopologyPoint(curve.GetEndPoint(1))));
        }

        LoopGapCloseResult closed = LoopGapCloser.Close(segments, _gapLimitFt, _connectedFt, _parallelSin, _collinearPerpFt, IntersectionEpsilon);

        if (closed.Inserted == 0 && closed.Corners == 0 && closed.Collinear == 0)
        {
            return (source, closed.Inserted, closed.Corners, closed.Collinear);
        }

        double z = source[0].GetEndPoint(0).Z;
        var result = new List<Curve>(closed.Segments.Count);

        foreach (PlanarSegment segment in closed.Segments)
        {
            result.Add(Line.CreateBound(TopologyXyz.ToXyz(segment.Start, z), TopologyXyz.ToXyz(segment.End, z)));
        }

        return (result, closed.Inserted, closed.Corners, closed.Collinear);
    }
}
