namespace AutoDimensionModule.Core;

public sealed record PlanDimensionOptions(
    bool CreatePerimeterDimensions = true,
    bool CreateRoomDimensions = true,
    bool UseDebugLines = true)
{
    public static PlanDimensionOptions Default { get; } = new();
}
