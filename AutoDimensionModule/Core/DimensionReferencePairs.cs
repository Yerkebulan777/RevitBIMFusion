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

    /// <summary>Существующие размеры связывают все ссылки цепочки в одно целое: новый размер ничего не добавит. Порядок ссылок не важен.</summary>
    internal bool Covers(IReadOnlyList<string> references)
    {
        if (references.Count < 2)
        {
            return false;
        }

        var reached = new HashSet<int> { 0 };
        var queue = new Queue<int>([0]);
        while (queue.Count > 0)
        {
            int from = queue.Dequeue();
            for (int to = 0; to < references.Count; to++)
            {
                if (!reached.Contains(to) && _pairs.Contains(Pair(references[from], references[to])) && reached.Add(to))
                {
                    queue.Enqueue(to);
                }
            }
        }

        return reached.Count == references.Count;
    }

    private static (string, string) Pair(string a, string b)
        => string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
}
