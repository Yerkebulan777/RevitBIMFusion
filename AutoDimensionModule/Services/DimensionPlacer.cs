using System.Collections.Generic;
using System.Linq;
using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>
/// Чистый (без Revit API) планировщик порядка расстановки размеров.
/// Координатор строит входы из собранных линий, получает упорядоченный список и через
/// <see cref="DimensionCreator"/> создаёт размеры. Интерфейс модуля — поверхность для тестов:
/// порядок (периметр → горизонтальные → вертикальные, внутри группы по длине убыванию).
/// </summary>
internal readonly record struct DimensionPlacementLine(
    TopologyPoint Direction,
    double Length,
    DimensionTextShiftSizing Sizing,
    int SourceIndex);

internal static class DimensionPlacer
{
    internal static IReadOnlyList<DimensionPlacementLine> Plan(
        IReadOnlyList<DimensionPlacementLine> perimeter,
        IReadOnlyList<DimensionPlacementLine> rooms)
    {
        List<DimensionPlacementLine> perimeterOrdered = perimeter.OrderByDescending(static p => p.Length).ToList();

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

        horizontal.Sort(static (first, second) => second.Length.CompareTo(first.Length));
        vertical.Sort(static (first, second) => second.Length.CompareTo(first.Length));

        return [.. perimeterOrdered, .. horizontal, .. vertical];
    }
}
