using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum LineDimensionWitnessKind
{
    Along,
    Crossing,
    Skew,
}

// Ось элемента относительно размерной линии: угол Revit, 0.1°.
internal static class LineDimensionWitness
{
    internal static LineDimensionWitnessKind Classify(XYZ lineDirection, XYZ wallDirection)
    {
        if (lineDirection.IsZeroLength() || wallDirection.IsZeroLength())
        {
            return LineDimensionWitnessKind.Skew;
        }

        XYZ line = lineDirection.Normalize();
        XYZ wall = wallDirection.Normalize();
        return VectorHelper.IsParallel(line, wall)
            ? LineDimensionWitnessKind.Along
            : VectorHelper.IsPerpendicular(line, wall) ? LineDimensionWitnessKind.Crossing : LineDimensionWitnessKind.Skew;
    }

    // Факт грани шага 16 и ReferenceLedger. Skew — Other.
    internal static WitnessHost Host(LineDimensionWitnessKind kind) => kind switch
    {
        LineDimensionWitnessKind.Along => WitnessHost.Along,
        LineDimensionWitnessKind.Crossing => WitnessHost.Crossing,
        _ => WitnessHost.Other,
    };

    internal static bool IncludesHost(XYZ lineDirection, XYZ hostDirection)
        => Classify(lineDirection, hostDirection) != LineDimensionWitnessKind.Skew;
}
