namespace AutoDimensionTopology;

internal enum PlanarEdgeProvenance
{
    Source,
    Contact,
    GapBridge
}

internal sealed class PlanarGraphStats
{
    public int Intersections { get; set; }

    public int AcceptedContacts { get; set; }

    public int RejectedContacts { get; set; }

    public int DuplicateEdges { get; set; }
}

internal sealed class PlanarNode(TopologyPoint point, int index)
{
    public TopologyPoint Point { get; } = point;

    public int Index { get; } = index;

    public List<PlanarEdge> Edges { get; } = new();
}

internal sealed class PlanarEdge(TopologyInputSegment input, PlanarNode start, PlanarNode end, PlanarEdgeProvenance provenance)
{
    public TopologyInputSegment Input { get; } = input;

    public PlanarNode Start { get; } = start;

    public PlanarNode End { get; } = end;

    public PlanarEdgeProvenance Provenance { get; } = provenance;

    public bool Active { get; set; } = true;

    public double Length => Start.Point.DistanceTo(End.Point);

    public PlanarNode Other(PlanarNode node) => ReferenceEquals(node, Start) ? End : Start;
}

internal sealed class PlanarGraph(List<PlanarNode> nodes, List<PlanarEdge> edges, PlanarGraphStats stats)
{
    public List<PlanarNode> Nodes { get; } = nodes;

    public List<PlanarEdge> Edges { get; } = edges;

    public PlanarGraphStats Stats { get; } = stats;
}
