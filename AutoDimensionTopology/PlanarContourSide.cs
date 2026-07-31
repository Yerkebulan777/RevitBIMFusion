namespace AutoDimensionTopology;

/// <summary>Опорная линия стороны плоского контура.</summary>
public sealed record PlanarContourSide(
    TopologyPoint Origin,
    TopologyPoint Direction,
    TopologyPoint GraphStart,
    TopologyPoint GraphEnd);
