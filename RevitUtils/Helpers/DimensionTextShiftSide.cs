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
        if (segmentIndex == 0)
        {
            return DimensionTextShiftSide.Start;
        }

        if (segmentIndex == segmentCount - 1)
        {
            return DimensionTextShiftSide.End;
        }

        return precedingShiftCount % 2 == 0 ? DimensionTextShiftSide.Start : DimensionTextShiftSide.End;
    }
}
