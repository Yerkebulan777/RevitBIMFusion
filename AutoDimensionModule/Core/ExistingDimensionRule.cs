namespace AutoDimensionModule.Core;

internal static class ExistingDimensionRule
{
    internal static bool IsKept(bool marked, bool locked, int gridReferences, int otherReferences)
        => !marked && (locked || gridReferences > otherReferences);
}
