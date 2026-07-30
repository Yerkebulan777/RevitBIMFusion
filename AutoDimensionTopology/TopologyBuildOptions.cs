namespace AutoDimensionTopology;

/// <summary>Пороги и шаги построения topology-графа.</summary>
public sealed class TopologyBuildOptions
{
    public TopologyBuildOptions(double vertexMergeTolerance, double maxBridgeGap, double cellSize, double geometryEpsilon = 1e-9)
    {
        VertexMergeTolerance = vertexMergeTolerance;
        MaxBridgeGap = maxBridgeGap;
        CellSize = cellSize;
        GeometryEpsilon = geometryEpsilon;
    }

    /// <summary>Допуск объединения близких вершин.</summary>
    public double VertexMergeTolerance { get; }

    /// <summary>Максимальная длина безопасного моста через разрыв.</summary>
    public double MaxBridgeGap { get; }

    /// <summary>Шаг Outside-проб вдоль рёбер.</summary>
    public double CellSize { get; }

    /// <summary>Числовой допуск геометрических сравнений.</summary>
    public double GeometryEpsilon { get; }
}
