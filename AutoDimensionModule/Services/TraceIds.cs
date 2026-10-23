namespace AutoDimensionModule.Services;

internal sealed class TraceIds
{
    private readonly Dictionary<int, int[]> _parents = [];
    private int _next = 1;

    internal int Allocate(params int[] parents)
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
