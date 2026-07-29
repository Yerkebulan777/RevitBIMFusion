using Autodesk.Revit.DB;

namespace AutoDimensionModule.Models;

public enum RoomChainSkipReason
{
    Ready,
    ZeroLength,
    FewReferences,
    ApiFailed,
}

public sealed record RoomChainEvaluation(
    RoomChainSkipReason SkipReason,
    Line? DimensionLine,
    ReferenceArray? References,
    int ReferenceCount,
    double LengthMm);
