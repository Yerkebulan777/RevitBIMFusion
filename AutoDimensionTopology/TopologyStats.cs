namespace AutoDimensionTopology;

/// <summary>Диагностические счётчики построения topology-графа.</summary>
public sealed class TopologyStats
{
    private TopologyStats(PlanarGraphStats graph, TopologyFaceFinder.FaceSearchStats search, int exteriorCycles)
    {
        ExteriorPieces = graph.Intersections + graph.AcceptedContacts;
        DuplicateEdges = graph.DuplicateEdges;
        BridgedGaps = search.AddedGapBridges;
        PrunedEdges = search.PrunedEdges;
        Faces = search.FaceCount;
        ExteriorCycles = exteriorCycles;
        Degree1BeforePrune = search.Degree1BeforePrune;
        SnappedDeadEnds = graph.AcceptedContacts;
        PlanarIntersections = graph.Intersections;
        AcceptedContacts = graph.AcceptedContacts;
        RejectedContacts = graph.RejectedContacts;
        RemovedGraphBridges = search.RemovedGraphBridges;
        CyclicComponents = search.CyclicComponents;
        GridDisagreements = search.GridDisagreements;
    }

    /// <summary>Количество событий noding и контактов.</summary>
    public int ExteriorPieces { get; }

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

    /// <summary>Количество неудачных обходов; новый half-edge граф не сохраняет частичные обходы.</summary>
    public int WalkFailed => 0;

    /// <summary>Количество нулевых граней; они отбрасываются при перечислении.</summary>
    public int ZeroArea => 0;

    /// <summary>Количество жёстко отклонённых Outside-циклов; grid теперь только диагностика.</summary>
    public int OutsideRejected => 0;

    /// <summary>Количество дубликатов циклов; каждое полуребро принадлежит одной грани.</summary>
    public int DuplicateCycles => 0;

    /// <summary>Количество degree-1 узлов до восстановления разрывов.</summary>
    public int Degree1BeforePrune { get; }

    /// <summary>Старый distance-snap удалён.</summary>
    public double MinDegree1Gap => double.PositiveInfinity;

    /// <summary>Количество принятых контактных соединений.</summary>
    public int SnappedDeadEnds { get; }

    /// <summary>Крупнейшая отклонённая grid-грань больше не используется.</summary>
    public int LargestRejectedEdges => 0;

    /// <summary>Outside-пробы отклонённой грани больше не используются.</summary>
    public int LargestRejectedOutsideOk => 0;

    /// <summary>Внутренние пробы отклонённой грани больше не используются.</summary>
    public int LargestRejectedOutsideFail => 0;

    /// <summary>Площадь отклонённой grid-граня больше не используется.</summary>
    public double LargestRejectedAbsArea => 0;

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
