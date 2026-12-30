using Autodesk.Revit.DB;
using AutoDimensionModule.Planning;
using GeometryUtils;

namespace AutoDimensionModule.Dimensions;

internal static class LineDimensionWitness
{
    internal static WitnessHost ClassifyHostDirection(XYZ lineDirection, XYZ wallDirection)
    {
        if (lineDirection.IsZeroLength() || wallDirection.IsZeroLength())
        {
            return WitnessHost.Other;
        }

        XYZ line = lineDirection.Normalize();
        XYZ wall = wallDirection.Normalize();
        return VectorHelper.IsParallel(line, wall)
            ? WitnessHost.Along
            : VectorHelper.IsPerpendicular(line, wall) ? WitnessHost.Crossing : WitnessHost.Other;
    }

    internal static bool IncludesHost(XYZ lineDirection, XYZ hostDirection)
        => ClassifyHostDirection(lineDirection, hostDirection) != WitnessHost.Other;
}
