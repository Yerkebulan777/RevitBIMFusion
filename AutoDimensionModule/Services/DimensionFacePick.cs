namespace AutoDimensionModule.Services;

// Из близких параллельных граней стен остаётся одна: тоньше; при равной толщине — длиннее.
// Та же стена (HostId ≠ 0): выемка с Δalong + maxGap < max(Thickness) тоже схлопывается
// (maxGap — запас: Width в Revit может не совпасть с гранями).
// Два торца одной стены (длина в плане ≤ Thickness + maxGap) выемки снимаются оба:
// оставить один — всё ещё свидетель в цепочке.
// Ось Grid в том же зазоре проигрывает стене.
// Чистая геометрия без Revit API — линкуется в net8-тесты.
internal readonly record struct DimensionFacePick(
    double Thickness,
    double FaceLength,
    double Along,
    long HostId = 0,
    bool IsGrid = false)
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
            double gap = second.Along - first.Along;
            bool sameHost = first.HostId != 0 && first.HostId == second.HostId;
            bool close = gap <= maxGap
                || (sameHost && gap + maxGap < Math.Max(first.Thickness, second.Thickness));
            if (!close)
            {
                i++;
                continue;
            }

            if (sameHost && IsEndFace(first, maxGap) && IsEndFace(second, maxGap))
            {
                order.RemoveAt(i + 1);
                order.RemoveAt(i);
                if (i > 0)
                {
                    i--;
                }

                continue;
            }

            int drop = Beats(first, second) ? i + 1 : i;
            order.RemoveAt(drop);
            if (i > 0)
            {
                i--;
            }
        }

        order.Sort();
        return order;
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
