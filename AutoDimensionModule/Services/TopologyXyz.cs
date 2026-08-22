using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Единственное место конвертации XYZ ↔ TopologyPoint на границе Revit API в room-pipeline.
internal static class TopologyXyz
{
    public static TopologyPoint ToTopologyPoint(XYZ vector) => new(vector.X, vector.Y);

    public static XYZ ToXyz(TopologyPoint point, double z = 0) => new(point.X, point.Y, z);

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
        new ElementId((int)raw);
#endif
}
