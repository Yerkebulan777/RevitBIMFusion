namespace RevitUtils.Helpers;

internal static class DimensionTextShiftDelta
{
    internal static bool IncludeAlong(int segmentIndex, int segmentCount, bool hasAwayFromReferences)
    {
        if (!hasAwayFromReferences)
        {
            return true;
        }

        return segmentCount <= 1 || segmentIndex == 0 || segmentIndex == segmentCount - 1;
    }
}
