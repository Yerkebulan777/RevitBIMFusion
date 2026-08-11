using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Единственное место конвертации XYZ ↔ TopologyPoint на границе Revit API в room-pipeline.
internal static class TopologyXyz
{
    public static TopologyPoint ToTopologyPoint(XYZ vector) => new(vector.X, vector.Y);

    public static XYZ ToXyz(TopologyPoint point, double z = 0) => new(point.X, point.Y, z);
}
