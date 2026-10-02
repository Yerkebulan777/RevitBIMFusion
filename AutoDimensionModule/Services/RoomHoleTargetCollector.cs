using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Оси Grid и видимые на виде прямые стены: толще порога, плюс витраж.
// У витража нет Width, полутолщина 0. Зазор до оси его берёт. Дотягивание концов этот список не читает.
internal static class RoomHoleTargetCollector
{
    private static double MinWallWidthFt => UnitManager.MmToFoot(DimensionThresholds.WallReachMinWidthMm);

    public static List<RoomHoleGridReach.Axis> CollectGridAxes(View view, double cutZ)
    {
        var grids = new List<RoomHoleGridReach.Axis>();

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Grids]))
        {
            if (element is Grid { Curve: Line axis }
                && TryCreate(axis, halfWidth: 0, cutZ, ElementIdHelper.GetRaw(element.Id), out RoomHoleGridReach.Axis target))
            {
                grids.Add(target);
            }
        }

        return grids;
    }

    public static List<RoomHoleGridReach.Axis> CollectThickWallAxes(View view, double cutZ)
    {
        var walls = new List<RoomHoleGridReach.Axis>();

        foreach (Element element in ViewHelper.CollectInView(view, [BuiltInCategory.OST_Walls]))
        {
            if (element is not Wall wall
                || wall.Location is not LocationCurve { Curve: Line axis })
            {
                continue;
            }

            bool curtain = BoundaryWeightResolver.IsCurtain(wall);
            if (!curtain && wall.Width <= MinWallWidthFt)
            {
                continue;
            }

            double halfWidth = curtain ? 0 : wall.Width / 2.0;
            if (TryCreate(axis, halfWidth, cutZ, ElementIdHelper.GetRaw(wall.Id), out RoomHoleGridReach.Axis target))
            {
                walls.Add(target);
            }
        }

        return walls;
    }

    internal static bool TryCreate(Line axis, double halfWidth, double cutZ, long hostId, out RoomHoleGridReach.Axis target)
    {
        XYZ start = axis.GetEndPoint(0);
        XYZ delta = axis.GetEndPoint(1) - start;
        var planarDelta = new XYZ(delta.X, delta.Y, 0);
        if (planarDelta.IsZeroLength())
        {
            target = default;
            return false;
        }

        target = new RoomHoleGridReach.Axis(
            new XYZ(start.X, start.Y, cutZ), planarDelta.Normalize(), axis.ApproximateLength, halfWidth, hostId);
        return true;
    }
}
