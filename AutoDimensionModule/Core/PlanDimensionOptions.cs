namespace AutoDimensionModule.Core;

public sealed record PlanDimensionOptions(
    bool CreatePerimeterDimensions = true,
    bool CreateRoomDimensions = true,
    bool UseDebugLines = false)
{
    public static PlanDimensionOptions Default { get; } = new();

    public string TransactionName => (CreatePerimeterDimensions, CreateRoomDimensions, UseDebugLines) switch
    {
        (true, true, true) => "Debug perimeter + room lines",
        (true, true, false) => "Perimeter + room dimensions",
        (true, false, true) => "Debug perimeter lines",
        (true, false, false) => "Perimeter dimensions",
        (false, _, true) => "Debug room lines",
        _ => "Room dimensions",
    };
}
