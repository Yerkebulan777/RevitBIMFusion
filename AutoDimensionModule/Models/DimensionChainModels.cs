using Autodesk.Revit.DB;

namespace AutoDimensionModule.Models;

public enum DimensionChainSkipReason
{
    Ready,
    ZeroLength,
    FewReferences,
}

public sealed record DimensionChainEvaluation(
    DimensionChainSkipReason SkipReason,
    Line? DimensionLine,
    ReferenceArray? References,
    int ReferenceCount,
    double LengthMm);

public sealed record DimensionChainWriteResult(
    int Created,
    int Total,
    int SkippedZeroLength,
    int SkippedFewRefs,
    int SkippedApi,
    int SkippedDegenerate,
    int SkippedInvalidRefs = 0);
