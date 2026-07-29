namespace AutoDimensionModule.Core;

public sealed record PlanDimensionOptions(bool UseDebugLines = true)
{
    public static PlanDimensionOptions Default { get; } = new();

    public static PlanDimensionOptions Production { get; } = new(UseDebugLines: false);
}
