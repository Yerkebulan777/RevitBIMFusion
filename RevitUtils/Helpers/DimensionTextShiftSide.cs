namespace RevitUtils.Helpers;

internal enum DimensionTextShiftSide
{
    Start,
    End,
}

internal static class DimensionTextShiftSideResolver
{
    internal static DimensionTextShiftSide Resolve(int segmentIndex, int segmentCount, int precedingShiftCount)
    {
        return segmentIndex == 0
            ? DimensionTextShiftSide.Start
            : segmentIndex == segmentCount - 1
            ? DimensionTextShiftSide.End
            : precedingShiftCount % 2 == 0 ? DimensionTextShiftSide.Start : DimensionTextShiftSide.End;
    }
}
