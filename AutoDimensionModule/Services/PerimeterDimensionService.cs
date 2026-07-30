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
        GridFloodFill? outsideGrid,
        ILogger? logger = null)
    {
        (List<DimensionChainEvaluation> evaluations, PerimeterClusterSkipStats clusterStats, PerimeterDimensionSkipStats dimensionStats) =
            BuildEvaluations(view, perimeter, collectedForCentroid, outsideGrid, logger);

        DimensionChainWriteResult writeResult = DimensionChainWriter.CreateAll(doc, view, evaluations, logger, "Шаг 1c");
        dimensionStats.ApiFailed = writeResult.SkippedApi;

        LogSkipSummary(clusterStats, dimensionStats, logger);

        return writeResult;
    }


    /// <summary>Рисует замкнутый внешний контур или независимые наружные линии при отказе контура.</summary>
    public static int DrawDebugLines(View view, IList<Element> perimeter, IList<Element> collected, GridFloodFill? outsideGrid, ILogger? logger = null)
    {
        if (outsideGrid is null)
        {
            logger?.LogWarning("Контур периметра: flood-fill сетка недоступна");
            var empty = new PerimeterContourBuilder.BuildResult(
                [],
                new PerimeterContourBuilder.GraphStats(0, 0, AutoDimensionTopology.TopologyStats.Empty, 0),
                0,
                PerimeterContourBuilder.ContourGeometry.None);
            LogDebugContourSummary(empty, 0, logger);
            return DrawFallbackDimensionLines(view, perimeter, collected, outsideGrid, logger);
        }

        List<Wall> candidateWalls = [.. perimeter.OfType<Wall>()];
        List<Wall> allWalls = [.. collected.OfType<Wall>()];
        PerimeterContourBuilder.BuildResult result =
            PerimeterContourBuilder.Build(candidateWalls, allWalls, outsideGrid, view, logger);

        if (result.Lines.Count == 0)
        {
            LogDebugContourSummary(result, 0, logger);
            return DrawFallbackDimensionLines(view, perimeter, collected, outsideGrid, logger);
        }

        int drawn = DrawContour(view, result.Lines, logger);
        LogDebugContourSummary(result, drawn, logger);
        return drawn;
    }


    private static int DrawFallbackDimensionLines(View view, IList<Element> perimeter, IList<Element> collected, GridFloodFill? outsideGrid, ILogger? logger)
    {
        (List<DimensionChainEvaluation> evaluations, _, _) =
            BuildEvaluations(view, perimeter, collected, outsideGrid, logger);
        int total = 0;
        int drawn = 0;

        foreach (DimensionChainEvaluation evaluation in evaluations)
        {
            if (evaluation.DimensionLine is not Line line)
            {
                continue;
            }

            total++;

            if (PlanDebugLineHelper.TryDraw(view.Document, view, line, _perimeterColor, PlanDebugLineHelper.DefaultWeight, logger, "Периметр debug fallback"))
            {
                drawn++;
            }
        }

        logger?.LogWarning(
            "Шаг 1c debug: замкнутый контур не построен — fallback наружных линий, нарисовано={Drawn}/{Total}",
            drawn,
            total);
        return drawn;
    }


    private static int DrawContour(View view, IReadOnlyList<Line> contour, ILogger? logger)
    {
        using var subTransaction = new SubTransaction(view.Document);
        TransactionStatus startStatus = subTransaction.Start();

        if (startStatus != TransactionStatus.Started)
        {
            logger?.LogWarning("Контур периметра: SubTransaction не запущена, статус={Status}", startStatus);
            return 0;
        }

        foreach (Line line in contour)
        {
            if (PlanDebugLineHelper.TryDraw(view.Document, view, line, _perimeterColor, PlanDebugLineHelper.DefaultWeight, null, "Контур периметра"))
            {
                continue;
            }

            RollBackOrThrow(subTransaction);
            logger?.LogWarning("Контур периметра: Revit API отклонил сторону, все красные линии отменены");
            return 0;
        }

        TransactionStatus commitStatus = subTransaction.Commit();

        if (commitStatus == TransactionStatus.Committed)
        {
            return contour.Count;
        }

        if (subTransaction.GetStatus() == TransactionStatus.Started)
        {
            RollBackOrThrow(subTransaction);
        }
        else if (subTransaction.GetStatus() != TransactionStatus.RolledBack)
        {
            throw new InvalidOperationException($"SubTransaction контура завершилась со статусом {subTransaction.GetStatus()}");
        }

        logger?.LogWarning("Контур периметра: SubTransaction не зафиксирована, статус={Status}", commitStatus);
        return 0;
    }


    private static void RollBackOrThrow(SubTransaction subTransaction)
    {
        TransactionStatus rollbackStatus = subTransaction.RollBack();

        if (rollbackStatus != TransactionStatus.RolledBack)
        {
            throw new InvalidOperationException($"Не удалось отменить SubTransaction контура, статус {rollbackStatus}");
        }
    }


    private static void LogDebugContourSummary(PerimeterContourBuilder.BuildResult result, int drawn, ILogger? logger)
    {
        AutoDimensionTopology.TopologyStats topology = result.Graph.Topology;
        logger?.LogInformation(
            "Шаг 1c debug: красный контур — кандидатов={Candidates}, стен={Walls}, пересечений={Intersections}, контактов={Contacts}, контактовОтклонено={RejectedContacts}, дублей={Duplicates}, мостов={Bridged}, ветвей={Pruned}, graphBridges={GraphBridges}, граней={Faces}, компонент={Components}, gridРасхождений={GridDisagreements}, фасадFallback={FacadeFallbacks}, сторон={Sides}, geometry={Geometry}, нарисовано={Drawn}/{Total}",
            result.Graph.CandidateWalls,
            result.Graph.SourceWalls,
            topology.PlanarIntersections,
            topology.AcceptedContacts,
            topology.RejectedContacts,
            topology.DuplicateEdges,
            topology.BridgedGaps,
            topology.PrunedEdges,
            topology.RemovedGraphBridges,
            topology.Faces,
            topology.CyclicComponents,
            topology.GridDisagreements,
            result.Graph.FacadeAxisFallbacks,
            result.SelectedSides,
            result.Geometry,
            drawn,
            result.Lines.Count);
    }


    private static (List<DimensionChainEvaluation> Evaluations, PerimeterClusterSkipStats ClusterStats, PerimeterDimensionSkipStats DimensionStats) BuildEvaluations(
        View view,
        IList<Element> perimeter,
        IList<Element> collectedForCentroid,
        GridFloodFill? outsideGrid,
        ILogger? logger)
    {
        XYZ buildingCentroid = ComputeBuildingCentroid(collectedForCentroid);
        logger?.LogInformation(
            "Шаг 1b: центроид здания=[{X:F0},{Y:F0}] mm",
            UnitManager.FootToMm(buildingCentroid.X),
            UnitManager.FootToMm(buildingCentroid.Y));

        (List<(XYZ Direction, List<Element> Elements)> clusters, PerimeterClusterSkipStats clusterStats) =
            WallCollinearClusterer.Cluster(perimeter, buildingCentroid, outsideGrid, logger);

        var dimensionStats = new PerimeterDimensionSkipStats();
        var evaluations = new List<DimensionChainEvaluation>(clusters.Count);

        logger?.LogInformation("Шаг 1c: размеры периметра, сегментов={Total}", clusters.Count);

        for (int index = 0; index < clusters.Count; index++)
        {
            (XYZ direction, List<Element> elements) = clusters[index];
            List<Wall> walls = [.. elements.OfType<Wall>()];

            var context = new PerimeterChainContext(view, direction, buildingCentroid, outsideGrid, index, logger);

            DimensionChainEvaluation evaluation = EvaluateChain(context, walls, dimensionStats);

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
        PerimeterChainContext context,
        IList<Wall> walls,
        PerimeterDimensionSkipStats stats)
    {
        if (walls.Count < 2)
        {
            stats.SingleWallCluster++;
            context.Logger?.LogDebug(
                "Периметр #{Index}: {Count} стен < 2 — пропуск",
                context.Index,
                walls.Count);
            return DimensionChainWriter.FewReferences(null, new ReferenceArray(), 0);
        }

        if (!TryBuildChain(context, walls, out Line dimLine, out ReferenceArray references))
        {
            stats.FewReferences++;
            context.Logger?.LogDebug(
                "Периметр #{Index}: refs={Refs} < 2",
                context.Index,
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
        PerimeterChainContext context,
        IList<Wall> walls,
        out Line dimLine,
        out ReferenceArray references)
    {
        dimLine = null!;
        references = new ReferenceArray();

        XYZ wallAxis = context.WallAxis;
        XYZ outwardAxis = ResolveOutwardAxis(context, walls);

        if (outwardAxis.IsZeroLength())
        {
            return false;
        }

        View view = context.View;
        Document doc = view.Document;
        double endpointGap = UnitManager.MmToFoot(PlanDimensionThresholds.EndpointGapMm);
        double probeInset = UnitManager.MmToFoot(PlanDimensionThresholds.EndCapProbeInsetMm);
        double rayMargin = UnitManager.MmToFoot(PlanDimensionThresholds.EndCapRayMarginMm);
        var entries = new List<(Reference Reference, double Projection, ElementId WallId)>();
        double outwardExtent = double.MinValue;
        double alongMin = double.MaxValue;
        double alongMax = double.MinValue;
        int facadeFaces = 0;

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

            // Наружная координата сегмента — по реальной фасадной грани, выбранной уже известным
            // (по сетке) направлением наружу: центроид сюда больше не входит, поэтому невыпуклый
            // план не может вернуть внутреннюю грань. Ось + полтолщины — только нижняя граница:
            // при привязке линии расположения не по центру она занижена, но Math.Max не навредит.
            outwardExtent = Math.Max(
                outwardExtent,
                line.Evaluate(0.5, true).DotProduct(outwardAxis) + (wall.Width * 0.5));

            if (WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis(
                    wall,
                    outwardAxis,
                    out _,
                    out XYZ facadeCenter))
            {
                outwardExtent = Math.Max(outwardExtent, facadeCenter.DotProduct(outwardAxis));
                facadeFaces++;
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

        // Ни одной реальной фасадной грани — положение линии осталось бы на грубой оценке
        // «ось + полтолщины», которая врёт при привязке не по центру и обнуляется при Width = 0
        // (витраж). Прежнее поведение: сегмент отбрасывается, а не ставится наугад.
        if (facadeFaces == 0 || alongMax <= alongMin)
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
        XYZ elevation = XYZ.BasisZ * view.Origin.Z;
        XYZ basePoint = (wallAxis * alongMid) + (outwardAxis * (outwardExtent + offset)) + elevation;

        dimLine = Line.CreateBound(
            basePoint - (wallAxis * ((span / 2.0) + padding)),
            basePoint + (wallAxis * ((span / 2.0) + padding)));

        return true;
    }


    // Сторона «наружу» для сегмента. Основной критерий — flood-fill сетка шага 1 (пробы с обеих
    // сторон каждой стены). Центроид верен только для выпуклого плана: на Г/П-образном плане,
    // в нишах и у выступающих крыльев вектор «от центроида» смотрит внутрь и цепочка уезжает
    // внутрь здания. Сетка знает «снаружи» локально и от формы плана не зависит.
    // Fallback на центроид — только когда сетка не дала голосов; если и граней нет, направление
    // неизвестно, и XYZ.Zero отбрасывает сегмент вместо постановки линии наугад.
    private static XYZ ResolveOutwardAxis(PerimeterChainContext context, IList<Wall> walls)
    {
        XYZ candidate = XYZ.BasisZ.CrossProduct(context.WallAxis);

        if (candidate.IsZeroLength())
        {
            return XYZ.Zero;
        }

        candidate = candidate.Normalize();

        int gridVotes = context.OutsideGrid is null ? 0 : VoteOutwardByGrid(walls, candidate, context.OutsideGrid);

        if (gridVotes != 0)
        {
            context.Logger?.LogDebug(
                "Периметр #{Index}: сторона по сетке, голоса={Votes}, dir=[{X:F2},{Y:F2}]",
                context.Index,
                gridVotes,
                candidate.X,
                candidate.Y);

            return gridVotes > 0 ? candidate : candidate.Negate();
        }

        double sum = 0;
        int count = 0;

        foreach (Wall wall in walls)
        {
            if (!WallFaceReferenceHelper.TryGetOutwardFacadeFace(
                    wall,
                    context.WallAxis,
                    context.BuildingCentroid,
                    out _,
                    out XYZ faceCenter))
            {
                continue;
            }

            sum += (faceCenter - context.BuildingCentroid).DotProduct(candidate);
            count++;
        }

        context.Logger?.LogDebug(
            "Периметр #{Index}: сетка не дала голосов — сторона по центроиду ({Count} граней, sum={Sum:F2})",
            context.Index,
            count,
            sum);

        if (count == 0)
        {
            return XYZ.Zero;
        }

        return sum >= 0 ? candidate : candidate.Negate();
    }


    // Голосование за сторону «наружу» по сетке — сумма голосов стен сегмента.
    private static int VoteOutwardByGrid(IList<Wall> walls, XYZ candidate, GridFloodFill grid)
    {
        int votes = 0;

        foreach (Wall wall in walls)
        {
            votes += grid.VoteOutsideSide(wall, candidate);
        }

        return votes;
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
