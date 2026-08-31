using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Цели дотяга RoomHole (шаги 7 и 3): прямые оси Grid и прямые оси видимых стен ≥ 100 мм
// (не витражи). Revit-геометрия конвертируется в чистые оси RoomHoleGridReach здесь и только здесь.
internal static class RoomHoleTargetCollector
{
    private static readonly double MinWallWidthFt = UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallOnMinWidthMm);

    public static List<RoomHoleGridReach.Axis> CollectGridAxes(View view, double cutZ)
    {
        var grids = new List<RoomHoleGridReach.Axis>();

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Grids)
                     .WhereElementIsNotElementType())
        {
            if (element is Grid { Curve: Line axis } && AxisTarget.TryCreate(axis, halfWidth: 0, element.Id, cutZ, out AxisTarget target))
            {
                RoomHoleGridReach.Axis reachAxis = ToReachAxis(target);
                grids.Add(reachAxis);
            }
        }

        return grids;
    }

    public static List<RoomHoleGridReach.Axis> CollectThickWallAxes(View view, double cutZ)
    {
        var walls = new List<RoomHoleGridReach.Axis>();

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Walls)
                     .WhereElementIsNotElementType())
        {
            if (element is not Wall wall
                || BoundaryWeightResolver.IsCurtain(wall)
                || wall.Location is not LocationCurve { Curve: Line axis }
                || !view.IsElementVisibleInView(wall)
                || wall.Width < MinWallWidthFt
                || !AxisTarget.TryCreate(axis, wall.Width / 2.0, wall.Id, cutZ, out AxisTarget target))
            {
                continue;
            }

            RoomHoleGridReach.Axis reachAxis = ToReachAxis(target);
            walls.Add(reachAxis);
        }

        return walls;
    }

    private static RoomHoleGridReach.Axis ToReachAxis(AxisTarget target) =>
        new(target.Start, target.Direction, target.Length, target.HalfWidth);
}
