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
    private static readonly Color _perimeterColor = new(255, 0, 0);

    public static DimensionChainWriteResult CreateChains(
        Document doc,
        View view,
        IList<Element> perimeter,
        IList<Element> collectedForCentroid,
        ILogger? logger = null)
    {
        (List<DimensionChainEvaluation> evaluations, PerimeterClusterSkipStats clusterStats, PerimeterDimensionSkipStats dimensionStats) =
            BuildEvaluations(view, perimeter, collectedForCentroid, logger);

        DimensionChainWriteResult writeResult = DimensionChainWriter.CreateAll(doc, view, evaluations, logger, "Шаг 1c");
        dimensionStats.ApiFailed = writeResult.SkippedApi;

        LogSkipSummary(clusterStats, dimensionStats, logger);

        return writeResult;
    }


    /// <summary>Отладка размещения: рисует DimensionLine каждой цепочки красным DetailLine (без создания Dimension).</summary>
    public static int DrawDebugLines(
        Document doc,
        View view,
        IList<Element> perimeter,
        IList<Element> collectedForCentroid,
        ILogger? logger = null)
    {
        (List<DimensionChainEvaluation> evaluations, _, _) =
            BuildEvaluations(view, perimeter, collectedForCentroid, logger);

        int drawn = 0;

        foreach (DimensionChainEvaluation evaluation in evaluations)
        {
            if (evaluation.DimensionLine is null)
            {
                continue;
            }

            if (PlanDebugLineHelper.TryDraw(doc, view, evaluation.DimensionLine, _perimeterColor, PlanDebugLineHelper.DefaultWeight, logger, "Периметр debug"))
            {
                drawn++;
            }
        }

        logger?.LogInformation("Шаг 1c debug: нарисовано {Drawn} из {Total} линий периметра", drawn, evaluations.Count);

        return drawn;
    }


    private static (List<DimensionChainEvaluation> Evaluations, PerimeterClusterSkipStats ClusterStats, PerimeterDimensionSkipStats DimensionStats) BuildEvaluations(
        View view,
        IList<Element> perimeter,
        IList<Element> collectedForCentroid,
        ILogger? logger)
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

        return (evaluations, clusterStats, dimensionStats);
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

        Document doc = view.Document;
        double endpointGap = UnitManager.MmToFoot(PlanDimensionThresholds.EndpointGapMm);
        double probeInset = UnitManager.MmToFoot(PlanDimensionThresholds.EndCapProbeInsetMm);
        double rayMargin = UnitManager.MmToFoot(PlanDimensionThresholds.EndCapRayMarginMm);
        var entries = new List<(Reference Reference, double Projection, ElementId WallId)>();
        var outwardFaceCenters = new List<XYZ>();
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
            double startAlong = start.DotProduct(wallAxis);
            double endAlong = end.DotProduct(wallAxis);
            alongMin = Math.Min(alongMin, Math.Min(startAlong, endAlong));
            alongMax = Math.Max(alongMax, Math.Max(startAlong, endAlong));

            if (WallFaceReferenceHelper.TryGetOutwardFacadeFace(
                    wall,
                    wallAxis,
                    buildingCentroid,
                    out _,
                    out XYZ facadeCenter))
            {
                outwardFaceCenters.Add(facadeCenter);
            }

            // Refs — торцевые грани стены (нормаль ∥ направлению линии размера), а не боковая
            // фасадная грань (нормаль ⟂ ей): иначе проекция всех refs на линию размера
            // схлопывается в одну точку и Dimension получается вырожденным.
            XYZ ptMin = startAlong <= endAlong ? start : end;
            XYZ ptMax = startAlong <= endAlong ? end : start;
            XYZ towardMax = (ptMax - ptMin).Normalize();
            double inset = Math.Min(probeInset, ptMin.DistanceTo(ptMax) / 4.0);

            // Основной путь — ReferenceIntersector: реальное пересечение луча со стеной, устойчиво
            // к геометрии стыка/митра соседних стен. Фолбэк — проба у торца (TryGetClosestParallelFace),
            // если во view3D нет 3D-вида (ReferenceIntersector его требует).
            bool hasMin = WallFaceReferenceHelper.TryGetEndCapFaceByRay(
                doc, wall, ptMin - (towardMax * rayMargin), towardMax, out Reference minRef, out XYZ minCenter);

            if (!hasMin)
            {
                hasMin = WallFaceReferenceHelper.TryGetClosestParallelFace(
                    wall, ptMin + (towardMax * inset), wallAxis, out minRef, out minCenter);
            }

            if (hasMin)
            {
                entries.Add((minRef, minCenter.DotProduct(wallAxis), wall.Id));
            }

            bool hasMax = WallFaceReferenceHelper.TryGetEndCapFaceByRay(
                doc, wall, ptMax + (towardMax * rayMargin), towardMax.Negate(), out Reference maxRef, out XYZ maxCenter);

            if (!hasMax)
            {
                hasMax = WallFaceReferenceHelper.TryGetClosestParallelFace(
                    wall, ptMax - (towardMax * inset), wallAxis, out maxRef, out maxCenter);
            }

            if (hasMax)
            {
                entries.Add((maxRef, maxCenter.DotProduct(wallAxis), wall.Id));
            }
        }

        if (outwardFaceCenters.Count == 0 || alongMax <= alongMin)
        {
            return false;
        }

        entries.Sort((left, right) => left.Projection.CompareTo(right.Projection));

        double lastAppendedProjection = double.NegativeInfinity;
        ElementId lastAppendedWallId = ElementId.InvalidElementId;

        foreach ((Reference reference, double projection, ElementId wallId) in entries)
        {
            // Совпадающая проекция от ДРУГОЙ стены — стык соседних стен, один ref на двоих.
            // Совпадающая проекция от ТОЙ ЖЕ стены — оба торца короткой стены (< EndpointGapMm),
            // оставить оба: иначе короткая стена теряет собственную вторую референс-точку.
            bool duplicateJunction = references.Size > 0
                && projection - lastAppendedProjection < endpointGap
                && wallId != lastAppendedWallId;

            if (duplicateJunction)
            {
                continue;
            }

            references.Append(reference);
            lastAppendedProjection = projection;
            lastAppendedWallId = wallId;
        }

        if (!DimensionChainWriter.HasMinimumReferences(references.Size))
        {
            return false;
        }

        double offset = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterOffsetMm);
        double padding = endpointGap;
        double span = alongMax - alongMin;
        double alongMid = (alongMin + alongMax) / 2.0;
        double outwardCoord = outwardFaceCenters.Max(center => center.DotProduct(outwardAxis));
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
