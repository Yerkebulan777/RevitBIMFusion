namespace AutoDimensionTopology;

/// <summary>Прямолинейный наружный сегмент без зависимости от Revit API.</summary>
public sealed class TopologySegment
{
    public TopologySegment(long sourceId, TopologyPoint start, TopologyPoint end, TopologyPoint perpendicular, double halfWidth)
    {
        SourceId = sourceId;
        Start = start;
        End = end;
        Perpendicular = perpendicular.Normalize();
        HalfWidth = halfWidth;
    }

    /// <summary>Идентификатор исходного элемента адаптера.</summary>
    public long SourceId { get; }

    /// <summary>Начальная точка сегмента.</summary>
    public TopologyPoint Start { get; }

    /// <summary>Конечная точка сегмента.</summary>
    public TopologyPoint End { get; }

    /// <summary>Перпендикуляр сегмента для Outside-проб.</summary>
    public TopologyPoint Perpendicular { get; }

    /// <summary>Половина ширины исходного элемента.</summary>
    public double HalfWidth { get; }

    /// <summary>Длина сегмента.</summary>
    public double Length => Start.DistanceTo(End);
}
