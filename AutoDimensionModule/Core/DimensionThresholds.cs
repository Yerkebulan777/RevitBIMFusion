using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal static class DimensionThresholds
{
    private const double WidthEpsilon = 1e-9;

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
    public static double CollinearGapMm { get; set; } = 1000.0;
    public static double ContourFacadeExtendMaxMm { get; set; } = 5000.0;
    public static double ContourMinTurnSin { get; set; } = 0.5;
    public static double ContourParallelStubMaxDeg { get; set; } = 15.0;
    public static double ColumnAxisMinAspectRatio { get; set; } = 2.0;

    public static double InsulationByWidthMaxMm { get; set; } = 50.0;
    public static double InsulationLayersByWidthMaxMm { get; set; } = 100.0;
    public static double BrickworkByWidthMaxMm { get; set; } = 300.0;

    public const double FaceMatchMm = 15.0;

    // Stage 14: faces of one chain not farther than FacePickMm collapse to one, so no segment is shorter.
    // The notch and end-face rules inside one wall still use FaceMatchMm.
    public const double FacePickMm = 50.0;

    // Duplicate lines: faces of two lines are a geometric duplicate within FaceGeometryMm (position only, any Id)
    // and a host duplicate within FaceHostMm (same wall host Id).
    public const double FaceGeometryMm = 50.0;
    public const double FaceHostMm = 30.0;

    public const double CornerJoinMm = 30.0;
    public const int MinAlongDepthProbeCount = 3;
    public static double ElementSearchMm { get; set; } = 150.0;
    public static double RoomSquareMm { get; set; } = 150.0;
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
    public static double BrickworkMinLengthMm { get; set; } = 250.0;
    public static double AuxiliaryMinLengthMm { get; set; } = 500.0;
    public static double RetainedLineMinLengthMm { get; set; } = 300.0;

    public static double RoomOffsetBaseRightOrBelowMm { get; set; } = 500.0;
    public static double RoomOffsetBaseLeftOrAboveMm { get; set; } = 250.0;
    public static double RoomOffsetSmallAreaM2 { get; set; } = 5.0;
    public static double RoomOffsetMediumAreaM2 { get; set; } = 10.0;
    public static double RoomOffsetLargeAreaM2 { get; set; } = 15.0;
    public static double RoomOffsetSmallAxisGapMm { get; set; } = 1500.0;
    public static double RoomOffsetSmallAxisGapCorrectionMm { get; set; } = 50.0;
    public static double RoomOffsetMediumAxisGapMm { get; set; } = 3000.0;
    public static double RoomOffsetMediumAxisGapCorrectionMm { get; set; } = 100.0;
    public static double RoomOffsetLargeAxisGapMm { get; set; } = 5000.0;
    public static double RoomOffsetLargeAxisGapCorrectionMm { get; set; } = 150.0;
    public static double RoomOffsetShortLineMm { get; set; } = 1000.0;
    public static double RoomOffsetShortLineCorrectionMm { get; set; } = 150.0;
    public static double RoomOffsetShapeComplexityMin { get; set; } = 0.05;
    public static double RoomOffsetShapeCorrectionMm { get; set; } = 100.0;
    public static double WallAxisMinWidthMm { get; set; } = 30.0;
    public static double AlongProbeStepMm { get; set; } = 1000.0;

    public static double ResolveRoomOffsetMm(double inwardNormalX, double inwardNormalY)
    {
        bool rightOrBelow = inwardNormalX > SegmentMergePredicate.AlmostEqualTolerance
            || inwardNormalY < -SegmentMergePredicate.AlmostEqualTolerance;
        return rightOrBelow ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;
    }

    public static double ResolveRoomOffsetShortLineMm(double lengthMm)
        => lengthMm < RoomOffsetShortLineMm ? -RoomOffsetShortLineCorrectionMm : 0;

    public static double ResolveRoomOffsetShapeCorrectionMm(double isoperimetricAreaM2, int wallAxisGapMm, double shapeComplexity)
        => wallAxisGapMm != int.MaxValue
            && isoperimetricAreaM2 > RoomOffsetSmallAreaM2
            && wallAxisGapMm >= RoomOffsetSmallAxisGapMm
            && shapeComplexity >= RoomOffsetShapeComplexityMin
                ? RoomOffsetShapeCorrectionMm : 0;

    public static double ResolveRoomOffsetGapCorrectionMm(double isoperimetricAreaM2, int wallAxisGapMm)
    {
        if (wallAxisGapMm == int.MaxValue)
        {
            return 0;
        }

        if (isoperimetricAreaM2 > RoomOffsetLargeAreaM2 && wallAxisGapMm > RoomOffsetLargeAxisGapMm)
        {
            return RoomOffsetLargeAxisGapCorrectionMm;
        }

        if (isoperimetricAreaM2 > RoomOffsetMediumAreaM2 && wallAxisGapMm > RoomOffsetMediumAxisGapMm)
        {
            return RoomOffsetMediumAxisGapCorrectionMm;
        }

        if (isoperimetricAreaM2 > RoomOffsetSmallAreaM2 && wallAxisGapMm > RoomOffsetSmallAxisGapMm)
        {
            return RoomOffsetSmallAxisGapCorrectionMm;
        }

        return 0;
    }

    public static double ReachMinWidthMm { get; set; } = 50.0;
    public static double ReachMaxMm { get; set; } = 3000.0;
    public static double ReachToWallMaxMm { get; set; } = 1500.0;
    public static double ReachPastWallMm { get; set; } = 150.0;

    public static double MergeMaxPerpMm { get; set; } = 1500.0;
    public static double MergeWallAxisMinMm { get; set; } = 300.0;

    public static double DimLineScoreTieShare { get; set; } = 0.025;
    public const double MinimumDuplicateLineOverlapMm = 500;
    public static double DuplicateLineMinOverlapMm { get; set; } = MinimumDuplicateLineOverlapMm;

    public static double SimilarLineLengthMm { get; set; } = 500;
    public static double SimilarLineEndMm { get; set; } = 500;




    public static double PairOwnWallBestGapMm { get; set; } = 300;

    public static double PairOwnWallPenaltyGapMm { get; set; } = 3000;

    public static double MergeLineMinScore { get; set; } = 1;

    public static double MergePairMinScore { get; set; } = 1;

    public static double CriticalDensityStepMm { get; set; } = 50.0;

    public static double MeanDensityBestFacesPerMeter { get; set; } = 1.0;

    public static double MeanDensityWorstFacesPerMeter { get; set; } = 10.0;

    public static double SmallRoomWinnerKeepIdsMaxAreaM2 { get; set; } = 7.0;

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
