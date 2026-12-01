using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class ElementIdHelper
{
    public static long GetRaw(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

    public static ElementId Create(long raw) =>
#if NET5_0_OR_GREATER || REVIT2024
        new ElementId(raw);
#else
        new((int)raw);
#endif

    public static bool TryCreate(long raw, out ElementId id)
    {
#if !(NET5_0_OR_GREATER || REVIT2024)
        if (raw is < int.MinValue or > int.MaxValue)
        {
            id = ElementId.InvalidElementId;
            return false;
        }
#endif
        id = Create(raw);
        return true;
    }
}
