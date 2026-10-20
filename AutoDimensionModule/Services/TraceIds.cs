namespace AutoDimensionModule.Services;

// Номера линий прогона: по порядку создания (периметр → помещения от больших к малым → склейки).
// Меньший номер выигрывает ничьи этапов 10, 11 и 13 — номер не только подпись лога.
// Родители склеек, включая промежуточные, которые ни на одном снимке не появились, — для журнала.
internal sealed class TraceIds
{
    private readonly Dictionary<int, int[]> _parents = [];
    private int _next = 1;

    internal int Next(params int[] parents)
    {
        int id = _next++;
        if (parents.Length > 0)
        {
            _parents[id] = parents;
        }

        return id;
    }

    internal bool TryGetParents(int id, out int[] parents)
        => _parents.TryGetValue(id, out parents!);
}
