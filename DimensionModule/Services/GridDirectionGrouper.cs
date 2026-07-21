using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Группирует прямые оси по направлению относительно локальных осей вида.</summary>
public static class GridDirectionGrouper
{
    public static (IList<Grid> HorizontalGrids, IList<Grid> VerticalGrids) Group(IList<Grid> grids, View view)
    {
        XYZ right = view.RightDirection.Normalize();

        List<Grid> horizontalGrids = [];
        List<Grid> verticalGrids = [];

        foreach (Grid grid in grids)
        {
            if (grid.Curve is not Line line)
            {
                continue; // ponytail: изогнутые оси не поддерживаются в v1.
            }

            XYZ direction = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize();

            if (VectorHelper.IsParallel(direction, right))
            {
                horizontalGrids.Add(grid);
            }
            else
            {
                verticalGrids.Add(grid);
            }
        }

        return (horizontalGrids, verticalGrids);
    }
}
