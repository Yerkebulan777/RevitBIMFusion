namespace AutoDimensionTopology;

/// <summary>Результат построения topology-контура.</summary>
public sealed class TopologyBuildResult
{
    internal TopologyBuildResult(TopologyCycle? exteriorCycle, TopologyStats stats)
    {
        ExteriorCycle = exteriorCycle;
        Stats = stats;
    }

    /// <summary>Выбранный внешний цикл или null, если цикл не найден.</summary>
    public TopologyCycle? ExteriorCycle { get; }

    /// <summary>Диагностика всех этапов построения.</summary>
    public TopologyStats Stats { get; }
}
