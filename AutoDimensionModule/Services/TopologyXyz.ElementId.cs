using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static partial class TopologyXyz
{
    // Единственная копия сырого значения ElementId: R26 даёт long Value, R19 — int.
    public static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

    public static ElementId CreateElementId(long raw) =>
#if NET5_0_OR_GREATER || REVIT2024
        new ElementId(raw);
#else
        new((int)raw);
#endif
}
