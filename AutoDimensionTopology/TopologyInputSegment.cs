namespace AutoDimensionTopology;

/// <summary>Геометрический сегмент и признак существующего периметра.</summary>
public sealed class TopologyInputSegment
{
    public TopologyInputSegment(TopologySegment segment, bool isPerimeterCandidate)
    {
        Segment = segment;
        IsPerimeterCandidate = isPerimeterCandidate;
    }

    /// <summary>Геометрия исходной стены.</summary>
    public TopologySegment Segment { get; }

    /// <summary>Стена найдена существующим фильтром периметра.</summary>
    public bool IsPerimeterCandidate { get; }
}
