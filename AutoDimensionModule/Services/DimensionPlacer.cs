using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Чистый порядок цепочек: периметр → горизонтальные комнаты → вертикальные;
// внутри группы — больше уникальных BoundElementId на длину линии первыми.
internal sealed record DimensionPlacementLine(XYZ Direction, double Length, IReadOnlyList<long> BoundElementIds, int SourceIndex);

internal static class DimensionPlacer
{
    internal static IReadOnlyList<DimensionPlacementLine> Plan(IReadOnlyList<DimensionPlacementLine> perimeter, IReadOnlyList<DimensionPlacementLine> rooms)
    {
        List<DimensionPlacementLine> perimeterOrdered = [.. perimeter];
        SortByBoundDensity(perimeterOrdered);

        var horizontal = new List<DimensionPlacementLine>();
        var vertical = new List<DimensionPlacementLine>();
        foreach (DimensionPlacementLine room in rooms)
        {
            // Правило H/V — то же, что в PlanDimensionOptions.ForDirection (тип размера).
            if (Math.Abs(room.Direction.X) >= Math.Abs(room.Direction.Y))
            {
                horizontal.Add(room);
            }
            else
            {
                vertical.Add(room);
            }
        }

        SortByBoundDensity(horizontal);
        SortByBoundDensity(vertical);

        return [.. perimeterOrdered, .. horizontal, .. vertical];
    }

    private static void SortByBoundDensity(List<DimensionPlacementLine> lines)
    {
        lines.Sort(static (first, second) =>
        {
            double secondDensity = Density(second);
            double firstDensity = Density(first);
            int compared = secondDensity.CompareTo(firstDensity);
            return compared != 0 ? compared : first.SourceIndex.CompareTo(second.SourceIndex);
        });

        static double Density(DimensionPlacementLine line) =>
            line.Length <= 0 ? 0 : line.BoundElementIds.Count / line.Length;
    }
}
