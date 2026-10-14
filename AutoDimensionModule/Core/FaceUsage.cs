using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// В скольких живых линиях встречается каждая грань: коэффициент u счёта пары (DimPairScore.Shared).
// Один на проход склейки 10: линии входят через Add и выходят через Remove; грани линии различны (DimLine.ReferenceFaces).
internal sealed class FaceUsage
{
    private readonly Dictionary<FaceKey, int> _lines = [];

    internal void Add(IReadOnlyList<FaceKey> faces) => Shift(faces, 1);

    internal void Remove(IReadOnlyList<FaceKey> faces) => Shift(faces, -1);

    // Доля граней faces, которые есть хотя бы у одной живой линии, кроме left и right (родителей склейки). Граней нет — 0.
    internal double SharedShare(IReadOnlyList<FaceKey> faces, IReadOnlyList<FaceKey> left, IReadOnlyList<FaceKey> right)
    {
        int shared = 0;
        foreach (FaceKey key in faces)
        {
            if (_lines.TryGetValue(key, out int count) && count - (left.Contains(key) ? 1 : 0) - (right.Contains(key) ? 1 : 0) > 0)
            {
                shared++;
            }
        }

        return faces.Count == 0 ? 0 : (double)shared / faces.Count;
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
