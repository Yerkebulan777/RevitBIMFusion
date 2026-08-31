using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Конверсия XYZ ↔ TopologyPoint на границе GeometryUtils (Z отбрасывается / обнуляется).
internal static partial class TopologyXyz
{
    public static TopologyPoint ToTopologyPoint(XYZ vector) => new(vector.X, vector.Y);

    public static XYZ ToXyz(TopologyPoint point, double z = 0) => new(point.X, point.Y, z);

    public static XYZ ToPlanar(XYZ vector) => new(vector.X, vector.Y, 0);
}
