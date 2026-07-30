namespace AutoDimensionTopology;

/// <summary>Замкнутый цикл наружного контура.</summary>
public sealed class TopologyCycle
{
    internal TopologyCycle(IReadOnlyList<TopologyOrientedEdge> edges, double area)
    {
        Edges = edges;
        Area = area;
    }

    /// <summary>Рёбра цикла в порядке обхода.</summary>
    public IReadOnlyList<TopologyOrientedEdge> Edges { get; }

    /// <summary>Ориентированная площадь цикла в квадратных единицах входных данных.</summary>
    public double Area { get; }
}
