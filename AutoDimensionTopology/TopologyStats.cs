namespace AutoDimensionTopology;

/// <summary>Диагностические счётчики построения topology-графа.</summary>
public sealed class TopologyStats
{
    internal TopologyStats(int exteriorPieces, int duplicateEdges, int bridgedGaps, int prunedEdges, int faces, int exteriorCycles, int walkFailed, int zeroArea, int outsideRejected, int duplicateCycles, int degree1BeforePrune, double minDegree1Gap, int snappedDeadEnds, int largestRejectedEdges, int largestRejectedOutsideOk, int largestRejectedOutsideFail, double largestRejectedAbsArea)
    {
        ExteriorPieces = exteriorPieces;
        DuplicateEdges = duplicateEdges;
        BridgedGaps = bridgedGaps;
        PrunedEdges = prunedEdges;
        Faces = faces;
        ExteriorCycles = exteriorCycles;
        WalkFailed = walkFailed;
        ZeroArea = zeroArea;
        OutsideRejected = outsideRejected;
        DuplicateCycles = duplicateCycles;
        Degree1BeforePrune = degree1BeforePrune;
        MinDegree1Gap = minDegree1Gap;
        SnappedDeadEnds = snappedDeadEnds;
        LargestRejectedEdges = largestRejectedEdges;
        LargestRejectedOutsideOk = largestRejectedOutsideOk;
        LargestRejectedOutsideFail = largestRejectedOutsideFail;
        LargestRejectedAbsArea = largestRejectedAbsArea;
    }

    /// <summary>Количество наружных входных сегментов.</summary>
    public int ExteriorPieces { get; }

    /// <summary>Количество удалённых дубликатов рёбер.</summary>
    public int DuplicateEdges { get; }

    /// <summary>Количество добавленных мостов через допустимые разрывы.</summary>
    public int BridgedGaps { get; }

    /// <summary>Количество удалённых при prune рёбер.</summary>
    public int PrunedEdges { get; }

    /// <summary>Количество найденных граней до фильтрации.</summary>
    public int Faces { get; }

    /// <summary>Количество циклов, прошедших фильтр Outside.</summary>
    public int ExteriorCycles { get; }

    /// <summary>Количество неудачных обходов полурёбер.</summary>
    public int WalkFailed { get; }

    /// <summary>Количество циклов с нулевой площадью.</summary>
    public int ZeroArea { get; }

    /// <summary>Количество циклов, отклонённых проверкой Outside.</summary>
    public int OutsideRejected { get; }

    /// <summary>Количество циклов, отброшенных как дубликаты.</summary>
    public int DuplicateCycles { get; }

    /// <summary>Количество degree-1 узлов до snap и bridge.</summary>
    public int Degree1BeforePrune { get; }

    /// <summary>Минимальный зазор между исходными degree-1 узлами.</summary>
    public double MinDegree1Gap { get; }

    /// <summary>Количество схлопнутых близких degree-1 узлов.</summary>
    public int SnappedDeadEnds { get; }

    /// <summary>Число рёбер крупнейшей отклонённой грани.</summary>
    public int LargestRejectedEdges { get; }

    /// <summary>Количество Outside-проб крупнейшей отклонённой грани.</summary>
    public int LargestRejectedOutsideOk { get; }

    /// <summary>Количество внутренних проб крупнейшей отклонённой грани.</summary>
    public int LargestRejectedOutsideFail { get; }

    /// <summary>Абсолютная площадь крупнейшей отклонённой грани.</summary>
    public double LargestRejectedAbsArea { get; }
}
