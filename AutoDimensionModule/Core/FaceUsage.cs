using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

internal sealed class FaceUsage
{
    private readonly Dictionary<FaceKey, int> _lines = [];

    internal void Add(IReadOnlyList<FaceKey> faces) => AdjustUsageCounts(faces, 1);

    internal void Remove(IReadOnlyList<FaceKey> faces) => AdjustUsageCounts(faces, -1);

    internal double CalculateUniqueShare(IReadOnlyList<FaceKey> faces, IReadOnlyList<FaceKey> left, IReadOnlyList<FaceKey> right)
    {
        int unique = 0;
        foreach (FaceKey key in faces)
        {
            if (!_lines.TryGetValue(key, out int count) || count - (left.Contains(key) ? 1 : 0) - (right.Contains(key) ? 1 : 0) <= 0)
            {
                unique++;
            }
        }

        return faces.Count == 0 ? 0 : 2 * ((double)unique / faces.Count) - 1;
    }

    private void AdjustUsageCounts(IReadOnlyList<FaceKey> faces, int delta)
    {
        foreach (FaceKey key in faces)
        {
            _lines.TryGetValue(key, out int count);
            _lines[key] = count + delta;
        }
    }
}
