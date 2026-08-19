using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Цели дотяга RoomHole (шаги 7 и 8): прямые оси Grid и прямые оси видимых стен ≥ 100 мм
// (не витражи). Revit-геометрия конвертируется в чистые оси RoomHoleGridReach здесь и только здесь.
internal static class RoomHoleTargetCollector
{
    private static readonly double MinWallWidthFt = UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallOnMinWidthMm);

    public static RoomHoleGridReach.HoleTargets Collect(View view) => new(CollectGridAxes(view), CollectThickWallAxes(view));

    private static List<RoomHoleGridReach.Axis> CollectGridAxes(View view)
    {
        var grids = new List<RoomHoleGridReach.Axis>();

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Grids)
                     .WhereElementIsNotElementType())
        {
            if (element is Grid { Curve: Line axis } && AxisTarget.TryCreate(axis, halfWidth: 0, element.Id, out AxisTarget target))
            {
                grids.Add(ToReachAxis(target));
            }
        }

        return grids;
    }

    private static List<RoomHoleGridReach.Axis> CollectThickWallAxes(View view)
    {
        var walls = new List<RoomHoleGridReach.Axis>();

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Walls)
                     .WhereElementIsNotElementType())
        {
            if (element is not Wall wall
                || BoundaryWeightResolver.IsCurtain(wall)
                || wall.Location is not LocationCurve { Curve: Line axis }
                || !BoundaryWeightResolver.IsVisible(wall, view)
                || wall.Width < MinWallWidthFt
                || !AxisTarget.TryCreate(axis, wall.Width / 2.0, wall.Id, out AxisTarget target))
            {
                continue;
            }

            walls.Add(ToReachAxis(target));
        }

        return walls;
    }

    private static RoomHoleGridReach.Axis ToReachAxis(AxisTarget target) =>
        new(TopologyXyz.ToTopologyPoint(target.Start), TopologyXyz.ToTopologyPoint(target.Direction), target.Length, target.HalfWidth);
}
