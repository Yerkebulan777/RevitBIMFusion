using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

internal static class DimensionThresholds
{
    // ── Наружный периметр (flood-fill) ──────────────────────────────────────────────

    public const double PerimeterGridMarginMm = 1000.0;
    public const double PerimeterGridCellMm = 100.0;
    public const double PerimeterMinFacadeLengthMm = 300.0;

    // ── Размеры периметра / debug-контур ───────────────────────────────────────────

    public const double PerimeterOffsetMm = 1000.0;
    public const double EndpointGapMm = 200.0;
    public const double ContourCollinearPerpMm = 500.0;
    public const double ContourCollinearGapMm = 1500.0;
    public const double ContourRayMaxExtensionMm = 1500.0;
    public const double ContourFacadeExtendMaxMm = 5000.0;
    public const double ContourMinTurnSin = 0.5;
    public const double ContourParallelToleranceDeg = 3.0;
    public const double ContourParallelStubMaxDeg = 10.0;
    public const double ColumnAxisMinAspectRatio = 2.0;

    // ── Room Bounding по толщине стены ──────────────────────────────────────────────

    public const double RoomBoundingWallOnMinWidthMm = 100.0;

    // ── Finish-контур помещений + единый merge ──────────────────────────────────────

    public const double FinishBoundaryMergeMm = 300.0;
    public const double FinishBoundaryMergeGapMm = 1000.0;
    public const double ElementMatchToleranceMm = 300.0;

    // ── Единый фильтр после merge (по весу / sharedSmall) ───────────────────────────

    public static double MinLengthMmForWeight(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => 25.0,
        BoundaryWeight.Wall => 50.0,
        BoundaryWeight.Finish => 150.0,
        BoundaryWeight.Auxiliary => 1500.0,
        BoundaryWeight.Column => 3000.0,
        _ => 5000.0,
    };

    public const double SmallRoomAreaM2 = 10.0;
    public const double SharedBoundaryLengthToleranceMm = 300.0;

    // ── Offset внутрь помещения ────────────────────────────────────────────────────

    public const double RoomOffsetBaseRightOrBelowMm = 500.0;
    public const double RoomOffsetBaseLeftOrAboveMm = 250.0;
    public const double RoomOffsetSmallMm = -50.0;
    public const double RoomOffsetLargeMm = 50.0;
    public const double RoomOffsetLongLineDeltaMm = 50.0;
    public const double RoomOffsetShortLineDeltaMm = -50.0;
    public const double RoomOffsetLongLineLengthMm = 3000.0;
    public const double RoomOffsetShortLineLengthMm = 1000.0;
    public const double RoomOffsetSmallAreaM2 = 5.0;
    public const double RoomOffsetMediumAreaM2 = 10.0;
    public const double RoomInteriorStepMm = 50.0;
    public const double RoomPolygonProbeMm = 150.0;

    public static double ResolveRoomOffsetMm(double roomAreaM2, double faceLengthMm, double inwardNormalX, double inwardNormalY)
    {
        double baseOffsetMm = inwardNormalX > 0 || inwardNormalY < 0 ? RoomOffsetBaseRightOrBelowMm : RoomOffsetBaseLeftOrAboveMm;
        double correctionMm = 0;

        if (roomAreaM2 < RoomOffsetSmallAreaM2)
        {
            correctionMm += RoomOffsetSmallMm;
        }

        if (roomAreaM2 > RoomOffsetMediumAreaM2)
        {
            correctionMm += RoomOffsetLargeMm;
        }

        if (faceLengthMm > RoomOffsetLongLineLengthMm)
        {
            correctionMm += RoomOffsetLongLineDeltaMm;
        }

        if (faceLengthMm < RoomOffsetShortLineLengthMm)
        {
            correctionMm += RoomOffsetShortLineDeltaMm;
        }

        return baseOffsetMm + correctionMm;
    }
}
