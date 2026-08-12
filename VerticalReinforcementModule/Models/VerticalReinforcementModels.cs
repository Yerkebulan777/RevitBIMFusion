namespace VerticalReinforcementModule.Models;

public sealed record WallReinforcementRequest(
    string WallId,
    double DiameterMm,
    double StepMm,
    double OffsetMm,
    bool UseStartOffset);

public sealed record ReinforcementSegment(
    double StartX,
    double StartY,
    double EndX,
    double EndY,
    double DiameterMm,
    double SpacingMm);
