using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Чистый порядок цепочек: периметр → горизонтальные комнаты → вертикальные;
// внутри группы — больше уникальных BoundElementId на длину линии первыми.
internal sealed record DimensionLine(XYZ Direction, double Length, IReadOnlyList<long> BoundElementIds, int SourceIndex);

internal static class DimensionPlacer
{
    internal static IReadOnlyList<DimensionLine> Plan(IReadOnlyList<DimensionLine> perimeter, IReadOnlyList<DimensionLine> rooms)
    {
        List<DimensionLine> perimeterOrdered = [.. perimeter];
        SortByBoundDensity(perimeterOrdered);

        var horizontal = new List<DimensionLine>();
        var vertical = new List<DimensionLine>();
        foreach (DimensionLine room in rooms)
        {
            if (IsHorizontal(room.Direction))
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

    // При Project North ось X плана — горизонталь чертежа; диагональ 45° относится к горизонтали.
    internal static bool IsHorizontal(XYZ direction)
    {
        double absX = Math.Abs(direction.X);
        double absY = Math.Abs(direction.Y);
        return absX >= absY;
    }

    private static void SortByBoundDensity(List<DimensionLine> lines)
    {
        lines.Sort(static (first, second) =>
        {
            double secondDensity = Density(second);
            double firstDensity = Density(first);
            int compared = secondDensity.CompareTo(firstDensity);
            if (compared != 0)
            {
                return compared;
            }

            return first.SourceIndex.CompareTo(second.SourceIndex);
        });

        static double Density(DimensionLine line)
        {
            if (line.Length <= 0)
            {
                return 0;
            }

            double density = line.BoundElementIds.Count / line.Length;
            return density;
        }
    }
}
