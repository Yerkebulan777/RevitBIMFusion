namespace AutoDimensionTopology;

/// <summary>Диагностические счётчики построения topology-графа.</summary>
public sealed class TopologyStats
{
    private TopologyStats(PlanarGraphStats graph, TopologyFaceFinder.FaceSearchStats search, int exteriorCycles)
    {
        DuplicateEdges = graph.DuplicateEdges;
        BridgedGaps = search.AddedGapBridges;
        PrunedEdges = search.PrunedEdges;
        Faces = search.FaceCount;
        ExteriorCycles = exteriorCycles;
        Degree1BeforePrune = search.Degree1BeforePrune;
        PlanarIntersections = graph.Intersections;
        AcceptedContacts = graph.AcceptedContacts;
        RejectedContacts = graph.RejectedContacts;
        RemovedGraphBridges = search.RemovedGraphBridges;
        CyclicComponents = search.CyclicComponents;
        GridDisagreements = search.GridDisagreements;
    }

    /// <summary>Пустая статистика до запуска topology-построения.</summary>
    public static TopologyStats Empty { get; } = new(new PlanarGraphStats(), new TopologyFaceFinder.FaceSearchStats(), 0);

    /// <summary>Количество удалённых дубликатов рёбер.</summary>
    public int DuplicateEdges { get; }

    /// <summary>Количество безопасных мостов через разрывы.</summary>
    public int BridgedGaps { get; }

    /// <summary>Количество удалённых degree-1 рёбер.</summary>
    public int PrunedEdges { get; }

    /// <summary>Количество найденных граней.</summary>
    public int Faces { get; }

    /// <summary>Количество выбранных внешних циклов.</summary>
    public int ExteriorCycles { get; }

    /// <summary>Количество degree-1 узлов до восстановления разрывов.</summary>
    public int Degree1BeforePrune { get; }

    /// <summary>Количество точных planar-пересечений.</summary>
    public int PlanarIntersections { get; }

    /// <summary>Количество принятых контактных соединений.</summary>
    public int AcceptedContacts { get; }

    /// <summary>Количество отклонённых близких пар.</summary>
    public int RejectedContacts { get; }

    /// <summary>Количество удалённых graph bridges.</summary>
    public int RemovedGraphBridges { get; }

    /// <summary>Количество внешних boundary-компонент.</summary>
    public int CyclicComponents { get; }

    /// <summary>Количество проб, не подтверждённых grid.</summary>
    public int GridDisagreements { get; }

    internal static TopologyStats From(PlanarGraph graph, TopologyFaceFinder.FaceSearchResult search) =>
        new(graph.Stats, search.Stats, search.Exterior is null ? 0 : 1);
}
