using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum LineDimensionWitnessKind
{
    Along,
    Crossing,
    Skew,
}

// Ось элемента относительно размерной линии: тот же AlmostEqualTolerance, что у сбора Id.
internal static class LineDimensionWitness
{
    internal static LineDimensionWitnessKind Classify(TopologyPoint lineDirection, TopologyPoint wallDirection)
    {
        if (lineDirection.IsZeroLength() || wallDirection.IsZeroLength())
        {
            return LineDimensionWitnessKind.Skew;
        }

        TopologyPoint line = lineDirection.Normalize();
        TopologyPoint wall = wallDirection.Normalize();

        return SegmentMergePredicate.AreParallel(line, wall)
            ? LineDimensionWitnessKind.Along
            : SegmentMergePredicate.ArePerpendicular(line, wall) ? LineDimensionWitnessKind.Crossing : LineDimensionWitnessKind.Skew;
    }
}
