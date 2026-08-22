using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum LineDimensionWitnessKind
{
    Along,
    Crossing,
    Skew,
}

// Ось элемента относительно размерной линии: тот же допуск 1e-9, что у сбора Id.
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

        if (SegmentMergePredicate.AreParallel(line, wall))
        {
            return LineDimensionWitnessKind.Along;
        }

        if (SegmentMergePredicate.ArePerpendicular(line, wall))
        {
            return LineDimensionWitnessKind.Crossing;
        }

        return LineDimensionWitnessKind.Skew;
    }
}
