using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

internal readonly record struct SidedFace(double Mm, int Side, bool Item = false, long HostId = 0);

internal readonly record struct OppositeSegment(long First, long Second, double SegmentMm)
{
    internal bool IsShort => SegmentMm < DimensionThresholds.DuplicateShortSegmentMaxMm - DuplicateLineFilter.MmEpsilon;

    // Only neighbours in the chain after geometric duplicates have been removed form a segment.
    internal static OppositeSegment? Closest(List<SidedFace> faces, bool opposing = true,
        DimLine.OpposingWalls[]? frameParents = null, DimLine.OpposingWalls[]? itemParents = null)
    {
        faces.Sort(static (a, b) => a.Mm.CompareTo(b.Mm));
        OppositeSegment? closest = null;
        SidedFace? previous = null;
        int start = 0;
        foreach (SidedFace face in faces)
        {
            if (IsDuplicate(face))
            {
                continue;
            }

            SidedFace? prior = previous;
            previous = face;
            if (prior is not SidedFace left || left.Side == face.Side)
            {
                continue;
            }

            double gap = face.Mm - left.Mm;
            if (closest is { } best && gap >= best.SegmentMm)
            {
                continue;
            }

            if (FromDifferentParents(left, face))
            {
                closest = new(left.HostId, face.HostId, gap);
            }
            else if (FromDifferentParents(face, left))
            {
                closest = new(face.HostId, left.HostId, gap);
            }
        }
        return closest;

        bool FromDifferentParents(SidedFace frame, SidedFace item)
        {
            if (frame.Item != item.Item)
            {
                return opposing && item.Item;
            }

            foreach (var pair in (frame.Item ? itemParents : frameParents) ?? [])
            {
                if (pair.Frame.Contains(frame.HostId) && pair.Item.Contains(item.HostId) && !pair.Frame.Contains(item.HostId))
                {
                    return true;
                }
            }
            return false;
        }

        // The frame wins geometric ties, even when the current pair has equal normals.
        bool IsDuplicate(SidedFace face)
        {
            if (!face.Item && frameParents is not { Length: > 0 })
            {
                return false;
            }

            while (start < faces.Count && !FaceDuplicateRule.IsGeometric(faces[start].Mm - face.Mm))
            {
                start++;
            }
            for (int i = start; i < faces.Count && FaceDuplicateRule.IsGeometric(faces[i].Mm - face.Mm); i++)
            {
                SidedFace other = faces[i];
                if (face.Item != other.Item ? face.Item : FromDifferentParents(other, face))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
