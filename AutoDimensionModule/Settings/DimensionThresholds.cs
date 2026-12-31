using AutoDimensionModule.Lines;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Settings;

internal static class DimensionThresholds
{
    private const double WidthEpsilon = 1e-9;

    // Revit measurements are noisy: face gaps and thicknesses are compared in whole millimetres.
    public static double RoundMm(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    // Gap 0 is a duplicate face; otherwise the gap equals the wall thickness (whole mm, WallSideToleranceMm of slack).
    public static bool IsWallSideGap(double gapMm, double thicknessMm)
    {
        double gap = RoundMm(gapMm);
        double thickness = RoundMm(thicknessMm);
        return gap > 0 && thickness > 0 && Math.Abs(gap - thickness) <= WallSideToleranceMm;
    }

    public static double PerimeterGridMarginMm { get; set; } = 1000.0;
    public static double PerimeterGridCellMm { get; set; } = 100.0;
    public static double PerimeterMinFacadeLengthMm { get; set; } = 300.0;
    public static int PerimeterFacadeMaxWythes { get; set; } = 5;
    public static double PerimeterBearingWallMinMm { get; set; } = 200.0;
    public static double PerimeterSlabMinThicknessMm { get; set; } = 150.0;
    public static double PerimeterSlabMinAreaM2 { get; set; } = 250.0;
    public static double PerimeterSlabCoverMm { get; set; } = 1000.0;

    public static double PerimeterOffsetMm { get; set; } = 900.0;
    public static double PerimeterContourGuideMinWidthMm { get; set; } = 30.0;
    public static double PerimeterContourGuideMinLengthMm { get; set; } = 1000.0;
    public static double ContourCollinearPerpMm { get; set; } = 500.0;
    public static double CollinearGapMm { get; set; } = 1500.0;
    public static double ContourFacadeExtendMaxMm { get; set; } = 5000.0;
    public static double ContourMinTurnSin { get; set; } = 0.5;
    public static double ContourParallelStubMaxDeg { get; set; } = 15.0;
    public static double ColumnAxisMinAspectRatio { get; set; } = 2.0;

    public static double InsulationByWidthMaxMm { get; set; } = 50.0;
    public static double InsulationLayersByWidthMaxMm { get; set; } = 100.0;
    public static double BrickworkByWidthMaxMm { get; set; } = 300.0;

    public const double FaceMatchMm = 15.0;

    // Faces of one chain closer than FacePickMm (whole mm) collapse to one, so no segment is shorter.
    // Exception: two sides of one wall (gap = its thickness) stay, so a wall thinner than FacePickMm is still measured.
    // The notch and end-face rules inside one wall still use FaceMatchMm.
    public const double FacePickMm = 30.0;

    // Two sides of one wall: |gap - thickness| in whole mm; one mm covers the rounding of both values.
    public const double WallSideToleranceMm = 1.0;

    // Duplicate lines: faces of two lines are a geometric duplicate within FaceGeometryMm (position only, any Id)
    // and a host duplicate within FaceHostMm (same wall host Id).
    public const double FaceGeometryMm = 50.0;
    public const double FaceHostMm = 30.0;

    // DimStep.Dimensions journals a line pair without a shared face when its ends are this close along and across; diagnostics only.
    public const double NearMissEndsMm = 500.0;

    public const double CornerJoinMm = 30.0;

    // DimStep.Dimensions: comparable chains require at least ComparableMinOverlapMm along overlap (or full length of the shorter chain),
    // duplicate short segments up to DuplicateShortSegmentMaxMm (also the minimum along-line gap between opposite-side faces when DimStep.SmallRoom adopts faces), immediate drop when only RetainedMaxShortSegmentMm segments remain,
    // and unique connector segments >= LedgerConnectorMinMm (no upper cap).
    public const double ComparableMinOverlapMm = 500.0;
    public const double DuplicateShortSegmentMaxMm = 500.0;
    public const double RetainedMaxShortSegmentMm = 300.0;
    public const double LedgerConnectorMinMm = 1500.0;
    public const int MinAlongDepthProbeCount = 3;

    // DimStep.CrossMerge: between the midpoint and the better parent axis, the one with no parallel dimension line this close ahead wins over the score. Fixed policy, not settings (no catalog row).
    public const int MergeFrontLineClearanceMm = 1500;
    public const int MergeFrontLineMinLengthMm = 500;

    // A merged axis is never closer than MergeFrontFloorMm to a dimension line ahead that faces the opposite way, is at least MergeFrontFloorMinLengthMm long
    // and overlaps the axis along more than MergeFrontFloorOverlapShare of its length: such an axis moves back to the floor (DimStep.CrossMerge and DimStep.Dimensions). Fixed policy.
    public const double MergeFrontFloorMm = 300.0;
    public const double MergeFrontFloorMinLengthMm = 1500.0;
    public const double MergeFrontFloorOverlapShare = 0.5;

    // Room offset extra shift: only short light-weight lines in a big room with a large gap; capped and snapped to 50 mm.
    // Length bounds are fixed policy, not settings: strictly inside (RoomOffsetExtraLineMinMm, max by weight).
    private const double RoomOffsetExtraLineMinMm = 500.0;
    private const double RoomOffsetExtraLineMaxMm = 3000.0;
    private const double RoomOffsetExtraAuxiliaryMaxMm = 1500.0;
    private const double RoomOffsetExtraRoundStepMm = 50.0;

    public static double ElementSearchMm { get; set; } = 150.0;
    public static double RoomSquareMm { get; set; } = 300.0;
    public static double PerimeterSquareMm { get; set; } = 300.0;

    internal static int CalculateProbePieceCount(double lengthMm, double stepMm, int minCount = 1)
    {
        int minimum = Math.Max(1, minCount);
        if (double.IsNaN(lengthMm) || double.IsNaN(stepMm) || lengthMm <= 0 || stepMm <= 0)
        {
            return minimum;
        }

        double ratio = lengthMm / stepMm;
        if (double.IsNaN(ratio))
        {
            return minimum;
        }

        if (double.IsInfinity(ratio) || ratio >= int.MaxValue)
        {
            return int.MaxValue;
        }

        int count = (int)Math.Round(ratio, MidpointRounding.AwayFromZero);
        return Math.Max(minimum, count);
    }

    public static double IfcLoopGapMm { get; set; } = 500.0;
    public static double IfcLoopCollinearPerpMm { get; set; } = 50.0;
    public static double FinishCollinearMergeMm { get; set; } = 30.0;
    public static double RoomCornerStitchMaxGapMm { get; set; } = 300.0;
    public static double RoomCornerStitchMinDeg { get; set; } = 30.0;
    public static double RoomCornerStitchMaxDeg { get; set; } = 120.0;
    public static double RoomInteriorStepMm { get; set; } = 50.0;
    public static double RoomPolygonProbeMm { get; set; } = 150.0;

    public static double InsulationMinLengthMm { get; set; } = 75.0;
    public static double RoomHoleMinLengthMm { get; set; } = 150.0;
    public static double BrickworkMinLengthMm { get; set; } = 300.0;
    public static double AuxiliaryMinLengthMm { get; set; } = 500.0;
    public static double EdgeGridSegmentMaxMm { get; set; } = 3000.0;

    // A merge across a wall between two parents already inside its limit never puts the axis closer than this to the wall face (capped by the side limit).
    public const double MergeWallFloorMm = 300.0;

    // Fixed policy, not settings (no catalog row): a merged axis of a same-shift pair never sits farther than this behind both parents.
    public const double MergeBehindParentMaxMm = 1500.0;

    public static double RoomOffsetBaseRightOrBelowMm { get; set; } = 500.0;
    public static double RoomOffsetBaseLeftOrAboveMm { get; set; } = 250.0;
    public static double RoomOffsetExtraAreaM2 { get; set; } = 5.0;
    public static double RoomOffsetExtraMinGapMm { get; set; } = 1500.0;
    public static double RoomOffsetExtraGapShare { get; set; } = 0.10;
    public static double RoomOffsetExtraMaxMm { get; set; } = 500.0;
    public static double RoomOffsetShortLineMm { get; set; } = 1000.0;
    public static double RoomOffsetShortLineCorrectionMm { get; set; } = 150.0;
    public static double WallMinWidthMm { get; set; } = 30.0;
    public static double WallStubMaxWidthMm { get; set; } = 150.0;
    public static double WallStubMaxLengthMm { get; set; } = 1500.0;
    public static double WallStubJoinToleranceMm { get; set; } = 5.0;
    public static double AlongProbeStepMm { get; set; } = 1000.0;

    internal static bool IsRightOrBelowNormal(double normalX, double normalY)
        => normalX > SegmentMergePredicate.AlmostEqualTolerance
            || normalY < -SegmentMergePredicate.AlmostEqualTolerance;

    public static double ResolveRoomOffsetMm(double inwardNormalX, double inwardNormalY)
        => IsRightOrBelowNormal(inwardNormalX, inwardNormalY) ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;

    public static double ResolveRoomOffsetShortLineMm(double lengthMm)
        => lengthMm < RoomOffsetShortLineMm ? -RoomOffsetShortLineCorrectionMm : 0;

    public static double ResolveRoomOffsetExtraMm(BoundaryWeight weight, double lengthMm, double isoperimetricAreaM2, int wallAxisGapMm)
    {
        double maxLengthMm = weight switch
        {
            BoundaryWeight.Insulation or BoundaryWeight.RoomHole or BoundaryWeight.Brickwork => RoomOffsetExtraLineMaxMm,
            BoundaryWeight.Auxiliary => RoomOffsetExtraAuxiliaryMaxMm,
            _ => 0,
        };
        if (lengthMm <= RoomOffsetExtraLineMinMm || lengthMm >= maxLengthMm
            || wallAxisGapMm == int.MaxValue
            || isoperimetricAreaM2 <= RoomOffsetExtraAreaM2
            || wallAxisGapMm < RoomOffsetExtraMinGapMm)
        {
            return 0;
        }

        double shiftMm = Math.Min(wallAxisGapMm * RoomOffsetExtraGapShare, RoomOffsetExtraMaxMm);
        return Math.Min(SnapExtraMm(shiftMm), RoomOffsetExtraMaxMm);
    }

    internal static double SnapExtraMm(double shiftMm)
        => Math.Round(shiftMm / RoomOffsetExtraRoundStepMm, MidpointRounding.AwayFromZero) * RoomOffsetExtraRoundStepMm;

    public static double ReachMaxMm { get; set; } = 3000.0;
    public static double ReachToWallMaxMm { get; set; } = 1500.0;
    public static double ReachPastWallMm { get; set; } = 150.0;

    // Forward grid reach caps by wall weight (DimStep.Rooms): a RoomHole line reaches a grid up to 3000 mm, a Brickwork line up to 1500 mm,
    // and only when ReachMaxMm does not already cap it. Fixed policy, not settings (no catalog rows).
    public const double RoomHoleGridMaxReachMm = 3000.0;
    public const double BrickworkGridMaxReachMm = 1500.0;

    public static double MergeMaxPerpMm { get; set; } = 1500.0;
    // Hard ban on a merged axis next to a parallel wall face or a column face:
    // 500 mm (largeLimitMm) when the obstacle is ahead along the effective shift normal OR on Revit's text side (-X for vertical, +Y for horizontal),
    // 250 mm (smallLimitMm) only when behind the shift normal on the non-text side.
    internal static double ResolveMergeAxisClearanceMm(
        double shiftNormalX,
        double shiftNormalY,
        double axisPerp,
        double obstaclePerp,
        int normalSign = 1,
        double? largeLimitMm = null,
        double? smallLimitMm = null)
    {
        int awaySign = axisPerp > obstaclePerp ? 1 : -1;
        bool ahead = (obstaclePerp - axisPerp) * normalSign > 0;
        bool onTextSide = IsRightOrBelowNormal(shiftNormalX * awaySign, shiftNormalY * awaySign);
        return (ahead || onTextSide) ? largeLimitMm ?? RoomOffsetBaseRightOrBelowMm : smallLimitMm ?? RoomOffsetBaseLeftOrAboveMm;
    }

    public static double DimLineScoreTieShare { get; set; } = 0.005;
    public static double SimilarLineLengthMm { get; set; } = 500;
    public static double SimilarLineEndMm { get; set; } = 500;




    public static double PairOwnWallBestGapMm { get; set; } = 150;

    public static double PairOwnWallPenaltyGapMm { get; set; } = 1500;

    public static double MergeLineMinScore { get; set; } = 0;

    public static double MergePairMinScore { get; set; } = 0;

    public static double CommonEndTouchMm { get; set; } = 50.0;

    public static double CriticalDensityStepMm { get; set; } = 50.0;

    public static double MeanSegmentWorstMm { get; set; } = 100.0;

    public static double MeanSegmentBestMm { get; set; } = 1000.0;

    public static double SmallRoomCollinearPerpMm { get; set; } = 3000.0;

    public static double DimensionLineOverhangMm { get; set; } = 150.0;

    public static int PlanAxisRows { get; set; } = 3;

    public static int PlanMaxChainProbes { get; set; } = 100;

    public static int PlanMaxSimulations { get; set; } = 10000;

    public static double CrossesToleranceMm { get; set; } = 60.0;
    public static double TextLineMinNeighborLengthMm { get; set; } = 3000.0;
    public static double OwnWallMaxMm { get; set; } = 1500.0;

    public static double ParallelWallAxisMaxMm { get; set; } = 3000.0;
    public static double HandOffCoverToleranceMm { get; set; } = 500.0;

    internal static bool IsBearingWallWidth(double width) =>
        width >= UnitManager.MmToFoot(PerimeterBearingWallMinMm) - WidthEpsilon;
}
