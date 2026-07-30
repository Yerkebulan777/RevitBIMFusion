namespace AutoDimensionTopology;

/// <summary>Строит внешний цикл из двумерных сегментов стен.</summary>
public static class TopologyBuilder
{
    /// <summary>Строит planar-граф и выбирает внешнюю boundary-компоненту.</summary>
    public static TopologyBuildResult Build(IReadOnlyList<TopologyInputSegment> segments, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        if (outsideProbe is null)
        {
            throw new ArgumentNullException(nameof(outsideProbe));
        }

        PlanarGraph graph = PlanarGraphBuilder.Build(segments, options);
        TopologyFaceFinder.FaceSearchResult search = TopologyFaceFinder.FindExterior(graph, options, outsideProbe);
        TopologyStats stats = TopologyStats.From(graph, search);
        return new TopologyBuildResult(search.ToTopologyCycle(), stats);
    }
}
