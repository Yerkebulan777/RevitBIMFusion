using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Планарная проекция XYZ (Z обнуляется) и подъём на cut plane.
internal static partial class TopologyXyz
{
    public static XYZ ToPlanar(XYZ vector) => new(vector.X, vector.Y, 0);

    public static XYZ WithZ(XYZ point, double z) => new(point.X, point.Y, z);
}
