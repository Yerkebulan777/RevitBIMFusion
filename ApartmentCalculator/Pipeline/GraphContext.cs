#nullable enable

using ApartmentCalculator.Model;
using Autodesk.Revit.DB;

namespace ApartmentCalculator.Pipeline;

public sealed record GraphContext
{
    public required Dictionary<ElementId, RoomInfo> Graph { get; init; }
    public required List<XYZ> LiftPoints { get; init; }
    public required List<XYZ> StairPoints { get; init; }
    public required List<XYZ> TambourPoints { get; init; }
    public required XYZ PlanCenter { get; init; }
    public required double PlanHeight { get; init; }
    public required double PlanWidth { get; init; }
}
