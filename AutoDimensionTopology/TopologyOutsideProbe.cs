namespace AutoDimensionTopology;

/// <summary>Проверяет, находится ли пробная точка с указанной стороны сегмента снаружи.</summary>
public delegate bool TopologyOutsideProbe(TopologyPoint point, TopologyPoint normal, double halfWidth);
