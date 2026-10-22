using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class CanonicalLineBuilder
{
    public static Line Build(XYZ direction, XYZ shiftNormal, double alongMin, double alongMax, double perpOffset, double elevation = 0)
    {
        XYZ basisZ = XYZ.BasisZ * elevation;
        XYZ start = (direction * alongMin) + (shiftNormal * perpOffset) + basisZ;
        XYZ end = (direction * alongMax) + (shiftNormal * perpOffset) + basisZ;

        return start.IsAlmostEqualTo(end) ? Line.CreateBound(start, start + direction) : Line.CreateBound(start, end);
    }
}
