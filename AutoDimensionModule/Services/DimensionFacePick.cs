namespace AutoDimensionModule.Services;

// Выбор одной из близких параллельных граней (стена vs колонна, толщина, длина).
// Чистая геометрия без Revit API — линкуется в net8-тесты.
internal readonly record struct DimensionFacePick(
    long ElementId,
    bool IsWall,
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
            if (first.ElementId != second.ElementId
                && second.Along - first.Along <= maxGap)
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

    // Стена бьёт колонну; из стен — тоньше; при равной толщине — длиннее грань.
    private static bool Beats(DimensionFacePick left, DimensionFacePick right)
    {
        if (left.IsWall != right.IsWall)
        {
            return left.IsWall;
        }

        if (left.IsWall && left.Thickness != right.Thickness)
        {
            return left.Thickness < right.Thickness;
        }

        if (left.FaceLength != right.FaceLength)
        {
            return left.FaceLength > right.FaceLength;
        }

        return true;
    }
}
