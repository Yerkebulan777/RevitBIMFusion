namespace AutoDimensionModule.Models;

/// <summary>The room lines and the perimeter lines of a run: one value through the stages from DimStep.Rooms to DimStep.Creation, so no stage can take them in swapped order.</summary>
internal sealed record RunLines(List<DimLine> Rooms, List<DimLine> Perimeter)
{
    internal bool IsEmpty => Rooms.Count == 0 && Perimeter.Count == 0;

    internal static RunLines FromLines(IReadOnlyList<DimLine> lines)
        => new([.. lines.Where(static line => !line.IsPerimeter)], [.. lines.Where(static line => line.IsPerimeter)]);

    /// <summary>Perimeter chains come first in creation order; a copy, so changing it leaves the two lists as they are.</summary>
    internal List<DimLine> PerimeterFirst => [.. Perimeter, .. Rooms];

    /// <summary>Removes the matching lines from both lists and returns how many went.</summary>
    internal int RemoveAll(Predicate<DimLine> match) => Rooms.RemoveAll(match) + Perimeter.RemoveAll(match);
}
