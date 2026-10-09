using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Ось элемента относительно размерной линии: угол Revit, 0.1°.
// Along / Crossing / Other (бывший Skew) — те же значения, что WitnessHost для граней.
internal static class LineDimensionWitness
{
    internal static WitnessHost Classify(XYZ lineDirection, XYZ wallDirection)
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
        => Classify(lineDirection, hostDirection) != WitnessHost.Other;
}
