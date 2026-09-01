namespace AutoDimensionModule.Services;

// Из близких параллельных граней стен остаётся одна: тоньше; при равной толщине — длиннее.
// Чистая геометрия без Revit API — линкуется в net8-тесты.
internal readonly record struct DimensionFacePick(
    double Thickness,
    double FaceLength,
    double Along)
{
    internal static IReadOnlyList<int> Select(IReadOnlyList<DimensionFacePick> faces, double maxGap)
    {
        if (faces.Count == 0)
        {
            return [];
        }

        List<int> order = [.. Enumerable.Range(0, faces.Count)];
        order.Sort((left, right) =>
        {
            int along = faces[left].Along.CompareTo(faces[right].Along);
            if (along != 0)
            {
                return along;
            }

            return left.CompareTo(right);
        });

        int i = 0;
        while (i < order.Count - 1)
        {
            DimensionFacePick first = faces[order[i]];
            DimensionFacePick second = faces[order[i + 1]];
            if (second.Along - first.Along <= maxGap)
            {
                int drop = Beats(first, second) ? i + 1 : i;
                order.RemoveAt(drop);
                if (i > 0)
                {
                    i--;
                }

                continue;
            }

            i++;
        }

        order.Sort();
        return order;
    }

    private static bool Beats(DimensionFacePick left, DimensionFacePick right)
    {
        if (left.Thickness != right.Thickness)
        {
            return left.Thickness < right.Thickness;
        }

        bool sameLength = left.FaceLength == right.FaceLength;
        bool leftLonger = left.FaceLength > right.FaceLength;
        return sameLength || leftLonger;
    }
}
