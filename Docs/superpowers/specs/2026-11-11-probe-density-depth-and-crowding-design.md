# Design: Probe Density for Mean Depth and DimLine Crowding

## Context & Motivation

When calculating line depth (`MeanDepthProfile.MeasureMeanDepth`, `ScoreGapMm`, `Proportion`) and crowding (`DimLineCrowding.Measure`), probes were historically placed along the dimension line using `DimensionThresholds.CalculateProbePieceCount(length, AlongProbeStepMm)` with `AlongProbeStepMm = 1000.0` mm.
Any line of length $\le 1000$ mm (such as a 500 mm opening `RoomHole` chord) received only 1 probe at the midpoint ($t = 0.5$). If an obstacle (such as an off-center structural column) was located along the line away from the center, the single probe completely missed it, shooting past into distant walls and reporting a false large depth / false openness.

## Requirements

- Ensure lines receive at least `MinAlongDepthProbeCount = 3` probes for depth and crowding calculations to reliably detect off-center obstacles.
- Keep `minCount = 1` as default in `CalculateProbePieceCount` so other call sites (such as room boundary element probe) are not inadvertently impacted unless specified.
- Ensure probe count is monotonically non-decreasing with respect to length and inversely proportional to step.
- Maintain high performance on longer lines without excessive probe explosion.

## Design

1. **`DimensionThresholds.MinAlongDepthProbeCount`**:
   Defined as `public const int MinAlongDepthProbeCount = 3;`.
2. **`CalculateProbePieceCount`**:
   ```csharp
   internal static int CalculateProbePieceCount(double lengthMm, double stepMm, int minCount = 1)
   {
       int minimum = Math.Max(1, minCount);
       if (double.IsNaN(lengthMm) || double.IsNaN(stepMm) || lengthMm <= 0 || stepMm <= 0)
       {
           return minimum;
       }

       double ratio = lengthMm / stepMm;
       if (double.IsInfinity(ratio) || ratio >= int.MaxValue)
       {
           return int.MaxValue;
       }

       int count = (int)Math.Round(ratio, MidpointRounding.AwayFromZero);
       return Math.Max(minimum, count);
   }
   ```
3. **`MeanDepthProfile.MeasureMeanDepth` & `DimLineCrowding.BuildProbes`**:
   Pass `DimensionThresholds.MinAlongDepthProbeCount` (3) into `CalculateProbePieceCount`.
4. **Testing**:
   - Verify minimum probe enforcement and monotonicity across lengths in `FinishProbePieceCountTests`.
   - Verify short lines (e.g. 500 mm) with off-center obstacles (left and right) catch obstacles via adaptive probes in `MeanDepthProfileTests`.
   - Update tests affected by probe sample count changes on short/medium lines (`DimLineCrowdingTests`, `PlanWallAxesTests`, `SampledWallDepthTests`, `PairPackingMergeTests`).
