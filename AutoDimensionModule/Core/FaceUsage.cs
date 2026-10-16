using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// В скольких живых линиях встречается каждая грань: коэффициент Unique результата (DimMergeScore.Unique).
// Один на проход склейки 11: линии входят через Add и выходят через Remove; грани линии различны (DimLine.ReferenceFaces).
internal sealed class FaceUsage
{
    private readonly Dictionary<FaceKey, int> _lines = [];

    internal void Add(IReadOnlyList<FaceKey> faces) => Shift(faces, 1);

    internal void Remove(IReadOnlyList<FaceKey> faces) => Shift(faces, -1);

    // Уникальность среди живых линий без родителей left/right: 1 — все свои, −1 — все повторяются. Граней нет — 0.
    internal double UniqueShare(IReadOnlyList<FaceKey> faces, IReadOnlyList<FaceKey> left, IReadOnlyList<FaceKey> right)
    {
        int unique = 0;
        foreach (FaceKey key in faces)
        {
            if (!_lines.TryGetValue(key, out int count) || count - (left.Contains(key) ? 1 : 0) - (right.Contains(key) ? 1 : 0) <= 0)
            {
                unique++;
            }
        }

        return faces.Count == 0 ? 0 : 2.0 * unique / faces.Count - 1;
    }

    private void Shift(IReadOnlyList<FaceKey> faces, int delta)
    {
        foreach (FaceKey key in faces)
        {
            _lines.TryGetValue(key, out int count);
            _lines[key] = count + delta;
        }
    }
}
