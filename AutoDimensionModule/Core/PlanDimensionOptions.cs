namespace AutoDimensionModule.Core;

public sealed record PlanDimensionOptions(
    bool CreatePerimeterDimensions = true,
    bool CreateRoomDimensions = true,
    bool UseDebugLines = false)
{
    public static PlanDimensionOptions Default { get; } = new();
}
