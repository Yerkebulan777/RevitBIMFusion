namespace AutoDimensionModule.Core;

internal sealed class DimensionReferencePairs
{
    private readonly HashSet<(string, string)> _pairs = [];

    internal void Add(IReadOnlyList<string> references)
    {
        for (int i = 0; i < references.Count; i++)
        {
            for (int j = i + 1; j < references.Count; j++)
            {
                if (references[i] != references[j])
                {
                    _ = _pairs.Add(Pair(references[i], references[j]));
                }
            }
        }
    }

    internal bool Overlaps(IReadOnlyList<string> references) => Overlaps(references, out _);

    internal bool Overlaps(IReadOnlyList<string> references, out (string, string) pair)
    {
        for (int i = 0; i < references.Count; i++)
        {
            for (int j = i + 1; j < references.Count; j++)
            {
                pair = Pair(references[i], references[j]);
                if (_pairs.Contains(pair))
                {
                    return true;
                }
            }
        }

        pair = default;
        return false;
    }

    private static (string, string) Pair(string a, string b)
        => string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
}
