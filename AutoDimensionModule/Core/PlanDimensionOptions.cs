namespace AutoDimensionModule.Core;

public sealed record PlanDimensionOptions(
    bool CreatePerimeterDimensions = true,
    bool CreateRoomDimensions = true,
    bool UseDebugLines = true)
{
    public static PlanDimensionOptions Default { get; } = new();

    public static PlanDimensionOptions Production { get; } = new(UseDebugLines: false);

    public static PlanDimensionOptions PerimeterOnly { get; } = new(
        CreateRoomDimensions: false,
        UseDebugLines: false);
}
