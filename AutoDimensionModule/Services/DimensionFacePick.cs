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
            return along != 0 ? along : left.CompareTo(right);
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
        return left.Thickness != right.Thickness
            ? left.Thickness < right.Thickness
            : left.FaceLength == right.FaceLength || left.FaceLength > right.FaceLength;
    }
}
