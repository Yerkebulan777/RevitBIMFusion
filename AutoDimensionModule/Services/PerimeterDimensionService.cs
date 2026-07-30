using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Размерные цепочки по наружному периметру (Building Coder: iterate faces + ComputeReferences).
/// </summary>
public static class PerimeterDimensionService
{
    public static DimensionChainWriteResult CreateChains(
        Document doc,
        View view,
        IList<Element> perimeter,
        IList<Element> collectedForCentroid,
        ILogger? logger = null)
    {
        XYZ buildingCentroid = ComputeBuildingCentroid(collectedForCentroid);
        logger?.LogInformation(
            "Шаг 1b: центроид здания=[{X:F0},{Y:F0}] mm",
            UnitManager.FootToMm(buildingCentroid.X),
            UnitManager.FootToMm(buildingCentroid.Y));

        (List<(XYZ Direction, List<Element> Elements)> clusters, PerimeterClusterSkipStats clusterStats) =
            WallCollinearClusterer.Cluster(perimeter, buildingCentroid, logger);

        var dimensionStats = new PerimeterDimensionSkipStats();
        var evaluations = new List<DimensionChainEvaluation>(clusters.Count);

        logger?.LogInformation("Шаг 1c: размеры периметра, сегментов={Total}", clusters.Count);

        for (int index = 0; index < clusters.Count; index++)
        {
            (XYZ direction, List<Element> elements) = clusters[index];
            List<Wall> walls = [.. elements.OfType<Wall>()];

            DimensionChainEvaluation evaluation = EvaluateChain(
                view,
                walls,
                direction,
                buildingCentroid,
                index,
                dimensionStats,
                logger);

            evaluations.Add(evaluation);

            if (evaluation.SkipReason == DimensionChainSkipReason.Ready)
            {
                logger?.LogInformation(
                    "Периметр #{Index}: L={LengthMm:F0} mm, refs={Refs}, dir=[{X:F2},{Y:F2}]",
                    index,
                    evaluation.LengthMm,
                    evaluation.ReferenceCount,
                    direction.X,
                    direction.Y);
            }
        }

        DimensionChainWriteResult writeResult = DimensionChainWriter.CreateAll(doc, view, evaluations, logger, "Шаг 1c");
        dimensionStats.ApiFailed = writeResult.SkippedApi;

        LogSkipSummary(clusterStats, dimensionStats, logger);

        return writeResult;
    }


    public static DimensionChainEvaluation EvaluateChain(
        View view,
        IList<Wall> walls,
        XYZ wallAxis,
        XYZ buildingCentroid,
        int chainIndex,
        PerimeterDimensionSkipStats stats,
        ILogger? logger)
    {
        if (walls.Count < 2)
        {
            stats.SingleWallCluster++;
            logger?.LogDebug(
                "Периметр #{Index}: {Count} стен < 2 — пропуск",
                chainIndex,
                walls.Count);
            return DimensionChainWriter.FewReferences(null, new ReferenceArray(), 0);
        }

        if (!TryBuildChain(view, walls, wallAxis, buildingCentroid, out Line dimLine, out ReferenceArray references))
        {
            stats.FewReferences++;
            logger?.LogDebug(
                "Периметр #{Index}: refs={Refs} < 2",
                chainIndex,
                references.Size);
            return DimensionChainWriter.FewReferences(dimLine, references, dimLine?.Length is double length ? UnitManager.FootToMm(length) : 0);
        }

        return DimensionChainWriter.Ready(dimLine, references, UnitManager.FootToMm(dimLine.Length));
    }


    private static void LogSkipSummary(
        PerimeterClusterSkipStats clusterStats,
        PerimeterDimensionSkipStats dimensionStats,
        ILogger? logger)
    {
        var summary = new PerimeterSkipSummary(clusterStats, dimensionStats);

        if (summary.Total == 0)
        {
            return;
        }

        logger?.LogInformation(
            "Шаг 1c пропуски: notWall={NotWall}, notLinear={NotLinear}, noFace={NoFace}, singleWallSeg={SingleWallSeg}, singleWallCluster={SingleWallCluster}, refs<2={FewRefs}, API={ApiFailed}",
            clusterStats.NotWall,
            clusterStats.NotLinearWall,
            clusterStats.NoOutwardFace,
            clusterStats.SingleWallSegment,
            dimensionStats.SingleWallCluster,
            dimensionStats.FewReferences,
            dimensionStats.ApiFailed);
    }


    private static bool TryBuildChain(
        View view,
        IList<Wall> walls,
        XYZ wallAxis,
        XYZ buildingCentroid,
        out Line dimLine,
        out ReferenceArray references)
    {
        dimLine = null!;
        references = new ReferenceArray();

        XYZ outwardAxis = ResolveOutwardAxis(walls, wallAxis, buildingCentroid);

        if (outwardAxis.IsZeroLength())
        {
            return false;
        }

        var entries = new List<(Reference Reference, double Projection, XYZ FaceCenter)>();
        double alongMin = double.MaxValue;
        double alongMax = double.MinValue;

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve { Curve: Line line })
            {
                continue;
            }

            XYZ direction = line.Direction.Normalize();

            if (!VectorHelper.IsParallel(direction, wallAxis))
            {
                continue;
            }

            XYZ start = line.GetEndPoint(0);
            XYZ end = line.GetEndPoint(1);
            alongMin = Math.Min(alongMin, Math.Min(start.DotProduct(wallAxis), end.DotProduct(wallAxis)));
            alongMax = Math.Max(alongMax, Math.Max(start.DotProduct(wallAxis), end.DotProduct(wallAxis)));

            if (!WallFaceReferenceHelper.TryGetOutwardFacadeFace(
                    wall,
                    wallAxis,
                    buildingCentroid,
                    out Reference faceReference,
                    out XYZ faceCenter))
            {
                continue;
            }

            double projection = Math.Min(start.DotProduct(wallAxis), end.DotProduct(wallAxis));
            entries.Add((faceReference, projection, faceCenter));
        }

        entries.Sort((left, right) => left.Projection.CompareTo(right.Projection));

        foreach ((Reference reference, _, _) in entries)
        {
            references.Append(reference);
        }

        if (!DimensionChainWriter.HasMinimumReferences(references.Size) || alongMax <= alongMin)
        {
            return false;
        }

        double offset = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterOffsetMm);
        double padding = UnitManager.MmToFoot(PlanDimensionThresholds.EndpointGapMm);
        double span = alongMax - alongMin;
        double alongMid = (alongMin + alongMax) / 2.0;
        double outwardCoord = entries.Max(entry => entry.FaceCenter.DotProduct(outwardAxis));
        XYZ elevation = XYZ.BasisZ * view.Origin.Z;
        XYZ basePoint = (wallAxis * alongMid) + (outwardAxis * (outwardCoord + offset)) + elevation;

        dimLine = Line.CreateBound(
            basePoint - (wallAxis * ((span / 2.0) + padding)),
            basePoint + (wallAxis * ((span / 2.0) + padding)));

        return true;
    }


    private static XYZ ResolveOutwardAxis(IList<Wall> walls, XYZ wallAxis, XYZ buildingCentroid)
    {
        XYZ candidate = XYZ.BasisZ.CrossProduct(wallAxis);

        if (candidate.IsZeroLength())
        {
            return XYZ.Zero;
        }

        candidate = candidate.Normalize();
        double sum = 0;
        int count = 0;

        foreach (Wall wall in walls)
        {
            if (!WallFaceReferenceHelper.TryGetOutwardFacadeFace(
                    wall,
                    wallAxis,
                    buildingCentroid,
                    out _,
                    out XYZ faceCenter))
            {
                continue;
            }

            sum += (faceCenter - buildingCentroid).DotProduct(candidate);
            count++;
        }

        if (count == 0)
        {
            return candidate;
        }

        return sum >= 0 ? candidate : candidate.Negate();
    }


    /// <summary>Центроид здания по осям стен и точкам колонн (знак «наружу»).</summary>
    public static XYZ ComputeBuildingCentroid(IList<Element> elements)
    {
        var mids = new List<XYZ>();

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve when element is Wall or FamilyInstance:
                    mids.Add(locationCurve.Curve.Evaluate(0.5, true));
                    break;

                case LocationPoint locationPoint:
                    mids.Add(locationPoint.Point);
                    break;
            }
        }

        return mids.Count == 0 ? XYZ.Zero : VectorHelper.CalculateCentroid(mids);
    }
}
