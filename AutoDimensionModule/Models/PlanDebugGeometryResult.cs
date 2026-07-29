namespace AutoDimensionModule.Models;

public sealed record PlanDebugGeometryResult(
    int Drawn,
    int GroupCount,
    int SkippedShort,
    int SkippedOffset,
    int SkippedDraw);
