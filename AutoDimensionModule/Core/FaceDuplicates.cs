namespace AutoDimensionModule.Core;

// Дубль грани и дубль сегмента (GLOSSARY): одно правило для склейки 11 и ledger 14.
internal static class FaceDuplicates
{
    internal const double AlongMm = 30;

    // Ближайшая грань строго ближе AlongMm вдоль; -1, если такой нет.
    internal static int FindNearest<T>(IReadOnlyList<T> faces, Func<T, double> alongMm, double atMm)
    {
        int found = -1;
        double nearest = AlongMm;
        for (int k = 0; k < faces.Count; k++)
        {
            double distance = Math.Abs(alongMm(faces[k]) - atMm);
            if (distance < nearest)
            {
                found = k;
                nearest = distance;
            }
        }

        return found;
    }

    // Пара один к одному: грань соседа ближайшая к этой грани, и для неё ближайшая в цепочке — эта же грань.
    internal static int FindMatch<T>(IReadOnlyList<T> chain, int face, IReadOnlyList<T> other, Func<T, double> alongMm)
    {
        int index = FindNearest(other, alongMm, alongMm(chain[face]));
        return index >= 0 && FindNearest(chain, alongMm, alongMm(other[index])) == face ? index : -1;
    }

    // Позиции вдоль общей оси, отсортированы. Сегмент — соседние грани одной линии, оба конца которых — дубли соседних граней другой.
    internal static (int Faces, int Segments) Count(IReadOnlyList<double> leftMm, IReadOnlyList<double> rightMm)
    {
        int faces = 0;
        int segments = 0;
        int previous = -1;
        for (int k = 0; k < leftMm.Count; k++)
        {
            int match = FindMatch(leftMm, k, rightMm, static along => along);
            if (match < 0)
            {
                previous = -1;
                continue;
            }

            faces++;
            if (previous >= 0 && Math.Abs(match - previous) == 1)
            {
                segments++;
            }

            previous = match;
        }

        return (faces, segments);
    }

    // Доля дублей граней и сегментов от меньшей линии: 1 — меньшая линия целиком повторяет соседа.
    internal static double Share(IReadOnlyList<double> leftMm, IReadOnlyList<double> rightMm)
    {
        int fewer = Math.Min(leftMm.Count, rightMm.Count);
        if (fewer == 0)
        {
            return 0;
        }

        (int faces, int segments) = Count(leftMm, rightMm);
        return (double)(faces + segments) / (fewer + Math.Max(0, fewer - 1));
    }
}
