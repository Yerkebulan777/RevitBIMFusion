namespace AutoDimensionModule.Services;

// Близкие параллельные грани: тоньше, при равенстве длиннее. Grid в том же зазоре проигрывает стене.
// Выемка той же стены схлопывается; два торца короче Thickness + maxGap снимаются оба.
internal readonly record struct DimensionFacePick(
    double Thickness,
    double FaceLength,
    double Along,
    long HostId = 0,
    bool IsGrid = false)
{
    // dropped[i] — почему грань i снята: near (близкая параллельная) или ends (оба торца). null — осталась.
    internal static IReadOnlyList<int> Select(IReadOnlyList<DimensionFacePick> faces, double maxGap, string?[]? dropped = null, bool[]? excluded = null, bool[]? protectedFaces = null)
    {
        if (faces.Count == 0)
        {
            return [];
        }

        var order = new List<int>(faces.Count);
        for (int index = 0; index < faces.Count; index++)
        {
            if (excluded?[index] == true)
            {
                if (dropped is not null)
                {
                    dropped[index] = "crossing";
                }
            }
            else
            {
                order.Add(index);
            }
        }
        order.Sort((left, right) =>
        {
            int along = faces[left].Along.CompareTo(faces[right].Along);
            return along != 0 ? along : left.CompareTo(right);
        });

        int i = 0;
        while (i < order.Count - 1)
        {
            DimensionFacePick first = faces[order[i]];
            DimensionFacePick second = faces[order[i + 1]];
            double gap = second.Along - first.Along;
            bool sameHost = first.HostId != 0 && first.HostId == second.HostId;
            bool close = gap <= maxGap
                || (sameHost && gap + maxGap < Math.Max(first.Thickness, second.Thickness));
            if (!close)
            {
                i++;
                continue;
            }

            bool firstProtected = protectedFaces?[order[i]] == true;
            bool secondProtected = protectedFaces?[order[i + 1]] == true;
            if (firstProtected && secondProtected)
            {
                i++;
                continue;
            }

            if (!firstProtected && !secondProtected && sameHost && IsEndFace(first, maxGap) && IsEndFace(second, maxGap))
            {
                Mark(i, "ends");
                Mark(i + 1, "ends");
                order.RemoveAt(i + 1);
                order.RemoveAt(i);
                if (i > 0)
                {
                    i--;
                }

                continue;
            }

            bool keepFirst = firstProtected || (!secondProtected && Beats(first, second));
            int drop = keepFirst ? i + 1 : i;
            Mark(drop, "near");
            order.RemoveAt(drop);
            if (i > 0)
            {
                i--;
            }
        }

        order.Sort();
        return order;

        void Mark(int orderIndex, string reason)
        {
            if (dropped is not null)
            {
                dropped[order[orderIndex]] = reason;
            }
        }
    }

    private static bool IsEndFace(DimensionFacePick face, double maxGap) =>
        face.FaceLength <= face.Thickness + maxGap;

    private static bool Beats(DimensionFacePick left, DimensionFacePick right)
    {
        if (left.IsGrid != right.IsGrid)
        {
            return !left.IsGrid;
        }

        return left.Thickness != right.Thickness
            ? left.Thickness < right.Thickness
            : left.FaceLength >= right.FaceLength;
    }
}
