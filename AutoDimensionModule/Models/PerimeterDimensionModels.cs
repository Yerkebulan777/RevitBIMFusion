using AutoDimensionModule.Services;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

/// <summary>Контекст одной цепочки периметра: вид, ось сегмента, центроид, сетка «снаружи», индекс, логгер.</summary>
public sealed record PerimeterChainContext(
    View View,
    XYZ WallAxis,
    XYZ BuildingCentroid,
    GridFloodFill? OutsideGrid,
    int Index,
    ILogger? Logger);

/// <summary>Сводка пропусков на этапе кластеризации периметра (шаг 1b).</summary>
public sealed class PerimeterClusterSkipStats
{
    public int NotWall { get; set; }

    public int NotLinearWall { get; set; }

    public int NoOutwardFace { get; set; }

    public int SingleWallSegment { get; set; }

    public int Total =>
        NotWall + NotLinearWall + NoOutwardFace + SingleWallSegment;
}


/// <summary>Сводка пропусков на этапе dimension-цепочек периметра (шаг 1c).</summary>
public sealed class PerimeterDimensionSkipStats
{
    public int SingleWallCluster { get; set; }

    public int FewReferences { get; set; }

    public int ApiFailed { get; set; }

    public int Total =>
        SingleWallCluster + FewReferences + ApiFailed;
}


/// <summary>Объединённая Info-сводка пропусков периметра.</summary>
public sealed record PerimeterSkipSummary(
    PerimeterClusterSkipStats Cluster,
    PerimeterDimensionSkipStats Dimension)
{
    public int Total => Cluster.Total + Dimension.Total;
}
