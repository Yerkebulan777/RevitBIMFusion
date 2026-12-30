using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Settings;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Rooms;

internal static partial class RoomOffsetLineBuilder
{
    internal static DimLine BuildFinishLine(
        Line finish,
        Room room,
        RoomRef roomRef,
        double cutZ,
        TraceIds traceIds)
    {
        XYZ startPoint = finish.GetEndPoint(0);
        XYZ endPoint = finish.GetEndPoint(1);

        XYZ roomSideNormal = GeometryHelper.ResolveRoomSideNormal(
            finish,
            room,
            null,
            DimensionThresholds.RoomInteriorStepMm,
            DimensionThresholds.RoomPolygonProbeMm);

        XYZ start = new(startPoint.X, startPoint.Y, cutZ);
        XYZ end = new(endPoint.X, endPoint.Y, cutZ);
        XYZ hint = PlanarMath.Flatten(roomSideNormal);

        XYZ direction = VectorHelper.CanonicalGridDirection(end - start);
        XYZ shiftNormal = VectorHelper.ShiftToward(direction, hint);
        RoomLineCornerJoin.AxisSpan span = RoomLineCornerJoin.CreateAxisSpan(start, end, direction, shiftNormal);

        return new DimLine(
            span.Direction,
            span.ShiftNormal,
            span.AlongMin,
            span.AlongMax,
            span.PerpOffset,
            [roomRef])
        {
            TraceId = traceIds.Allocate(),
        };
    }
}
