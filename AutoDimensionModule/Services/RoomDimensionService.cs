using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 2d конвейера: построение линии размера → сбор ссылок → создание Dimension.
/// </summary>
public static class RoomDimensionService
{
    private const double PerpendicularTolerance = 1e-6;

    private static readonly double _endpointGap = UnitManager.MmToFoot(PlanDimensionThresholds.EndpointGapMm);

    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
    };

    public static DimensionChainWriteResult CreateChains(
        Document doc,
        View view,
        IReadOnlyList<RoomMergedLine> mergedLines,
        ILogger? logger = null)
    {
        var evaluations = new List<DimensionChainEvaluation>(mergedLines.Count);

        logger?.LogInformation("Шаг 2d: размеры, цепочек={Total}", mergedLines.Count);

        for (int index = 0; index < mergedLines.Count; index++)
        {
            DimensionChainEvaluation evaluation = EvaluateChain(doc, view, mergedLines[index], index, logger);
            evaluations.Add(evaluation);
        }

        return DimensionChainWriter.CreateAll(doc, view, evaluations, logger, "Шаг 2d");
    }


    public static DimensionChainEvaluation EvaluateChain(
        Document doc,
        View view,
        RoomMergedLine mergedLine,
        int chainIndex,
        ILogger? logger)
    {
        if (!TryBuildDimensionLine(view, mergedLine, out Line dimLine))
        {
            logger?.LogDebug("Цепочка #{Index}: нулевая длина", chainIndex);
            return DimensionChainWriter.ZeroLength();
        }

        double lengthMm = UnitManager.FootToMm(dimLine.Length);
        ReferenceArray references = CollectReferences(doc, mergedLine, logger);

        LogChainSummary(chainIndex, mergedLine, lengthMm, references.Size, logger);

        if (!DimensionChainWriter.HasMinimumReferences(references.Size))
        {
            return DimensionChainWriter.FewReferences(dimLine, references, lengthMm);
        }

        return DimensionChainWriter.Ready(dimLine, references, lengthMm);
    }


    private static void LogChainSummary(int chainIndex, RoomMergedLine mergedLine, double lengthMm, int refCount, ILogger? logger)
    {
        logger?.LogInformation(
            "Цепочка #{Index}: L={LengthMm:F0} mm, refs={Refs}, segs={Segs}, rooms={Rooms}, perp={PerpMm:F0} mm",
            chainIndex,
            lengthMm,
            refCount,
            mergedLine.Segments.Count,
            mergedLine.Rooms.Count,
            UnitManager.FootToMm(mergedLine.MergedPerpOffset));
    }


    /// <summary>Восстанавливает мировую линию из (along, perp) базиса direction × inwardNormal.</summary>
    public static bool TryBuildDimensionLine(View view, RoomMergedLine mergedLine, out Line dimLine)
    {
        dimLine = null!;

        double span = mergedLine.AlongMax - mergedLine.AlongMin;

        if (span < 1e-9)
        {
            return false;
        }

        XYZ direction = mergedLine.Direction;
        XYZ normal = mergedLine.InwardNormal;
        double elevation = view.Origin.Z;

        XYZ start = (direction * mergedLine.AlongMin) + (normal * mergedLine.MergedPerpOffset) + (XYZ.BasisZ * elevation);
        XYZ end = (direction * mergedLine.AlongMax) + (normal * mergedLine.MergedPerpOffset) + (XYZ.BasisZ * elevation);

        dimLine = Line.CreateBound(start, end);
        return true;
    }


    private static ReferenceArray CollectReferences(Document doc, RoomMergedLine mergedLine, ILogger? logger)
    {
        var entries = new List<(Reference Reference, double Projection)>();
        var seenWalls = new HashSet<ElementId>();
        XYZ direction = mergedLine.Direction;

        int parallelAdded = AddParallelWallReferences(doc, mergedLine, direction, entries, seenWalls, logger);
        int perpAdded = AddPerpendicularWallReferences(doc, mergedLine, direction, entries, seenWalls, logger);

        logger?.LogDebug(
            "Refs: parallel={Parallel}, perp={Perp}, total={Total}",
            parallelAdded,
            perpAdded,
            entries.Count);

        entries.Sort((left, right) => left.Projection.CompareTo(right.Projection));

        ReferenceArray references = new();

        foreach ((Reference reference, _) in entries)
        {
            references.Append(reference);
        }

        return references;
    }


    private static int AddParallelWallReferences(
        Document doc,
        RoomMergedLine mergedLine,
        XYZ direction,
        List<(Reference Reference, double Projection)> entries,
        HashSet<ElementId> seenWalls,
        ILogger? logger)
    {
        int added = 0;

        foreach (BoundarySegmentRef segmentRef in mergedLine.Segments)
        {
            if (segmentRef.BoundaryElementId == ElementId.InvalidElementId)
            {
                continue;
            }

            Element? element = doc.GetElement(segmentRef.BoundaryElementId);

            if (element is not Wall wall || !seenWalls.Add(wall.Id))
            {
                continue;
            }

            if (wall.Location is not LocationCurve { Curve: Line wallLine })
            {
                logger?.LogDebug("Wall {WallId}: не Line — пропуск parallel ref", wall.Id);
                continue;
            }

            if (!VectorHelper.IsParallel(wallLine.Direction, direction))
            {
                continue;
            }

            XYZ roomCentroid = GeometryHelper.CalculateRoomCentroid(segmentRef.Room);

            if (!TryPickInteriorFace(wall, roomCentroid, wallLine.Direction.Normalize(), out Reference? faceReference, out double projection))
            {
                seenWalls.Remove(wall.Id);
                logger?.LogDebug("Wall {WallId}: parallel face не найдена", wall.Id);
                continue;
            }

            entries.Add((faceReference, projection));
            added++;
        }

        return added;
    }


    private static int AddPerpendicularWallReferences(
        Document doc,
        RoomMergedLine mergedLine,
        XYZ direction,
        List<(Reference Reference, double Projection)> entries,
        HashSet<ElementId> seenWalls,
        ILogger? logger)
    {
        int added = 0;

        foreach (Room room in mergedLine.Rooms)
        {
            IList<IList<BoundarySegment>>? loops = room.GetBoundarySegments(_boundaryOptions);

            if (loops is null)
            {
                continue;
            }

            XYZ roomCentroid = GeometryHelper.CalculateRoomCentroid(room);

            foreach (IList<BoundarySegment> loop in loops)
            {
                foreach (BoundarySegment boundarySegment in loop)
                {
                    if (boundarySegment.ElementId == ElementId.InvalidElementId)
                    {
                        continue;
                    }

                    Element? element = doc.GetElement(boundarySegment.ElementId);

                    if (element is not Wall wall || !seenWalls.Add(wall.Id))
                    {
                        continue;
                    }

                    if (wall.Location is not LocationCurve { Curve: Line wallLine })
                    {
                        seenWalls.Remove(wall.Id);
                        continue;
                    }

                    XYZ wallDirection = wallLine.Direction.Normalize();

                    if (!VectorHelper.IsPerpendicular(wallDirection, direction, PerpendicularTolerance))
                    {
                        seenWalls.Remove(wall.Id);
                        continue;
                    }

                    XYZ start = wallLine.GetEndPoint(0);
                    XYZ end = wallLine.GetEndPoint(1);
                    double wallAlongMin = Math.Min(start.DotProduct(direction), end.DotProduct(direction));
                    double wallAlongMax = Math.Max(start.DotProduct(direction), end.DotProduct(direction));

                    if (wallAlongMax < mergedLine.AlongMin - _endpointGap ||
                        wallAlongMin > mergedLine.AlongMax + _endpointGap)
                    {
                        seenWalls.Remove(wall.Id);
                        continue;
                    }

                    if (!TryPickInteriorFace(wall, roomCentroid, direction, out Reference? faceReference, out _))
                    {
                        seenWalls.Remove(wall.Id);
                        logger?.LogDebug("Wall {WallId}: perp face не найдена", wall.Id);
                        continue;
                    }

                    XYZ mid = wallLine.Evaluate(0.5, true);
                    double projection = mid.DotProduct(direction);
                    entries.Add((faceReference, projection));
                    added++;
                }
            }
        }

        return added;
    }


    private static bool TryPickInteriorFace(
        Wall wall,
        XYZ roomCentroid,
        XYZ sortDirection,
        out Reference faceReference,
        out double projection)
    {
        faceReference = null!;
        projection = 0;

        if (wall.Location is not LocationCurve { Curve: Line wallLine })
        {
            return false;
        }

        XYZ wallAxis = wallLine.Direction.Normalize();

        if (!WallFaceReferenceHelper.TryGetInteriorFacadeFace(
                wall,
                wallAxis,
                roomCentroid,
                out faceReference,
                out _))
        {
            return false;
        }

        XYZ start = wallLine.GetEndPoint(0);
        XYZ end = wallLine.GetEndPoint(1);
        projection = Math.Min(start.DotProduct(sortDirection), end.DotProduct(sortDirection));
        return true;
    }
}
