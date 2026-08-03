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
    private static readonly double _endpointGap = UnitManager.MmToFoot(PlanDimensionThresholds.EndpointGapMm);

    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {
        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,
    };

    public static DimensionChainWriteResult CreateChains(
        Document doc,
        View view,
        IReadOnlyList<RoomLine> mergedLines,
        ILogger? logger = null)
    {
        var evaluations = new List<DimensionChainEvaluation>(mergedLines.Count);
        var roomBoundaryCache = new Dictionary<ElementId, RoomBoundaryInfo>();

        logger?.LogInformation("Шаг 2d: размеры, цепочек={Total}", mergedLines.Count);

        for (int index = 0; index < mergedLines.Count; index++)
        {
            DimensionChainEvaluation evaluation = EvaluateChain(doc, view, mergedLines[index], index, roomBoundaryCache, logger);
            evaluations.Add(evaluation);
        }

        return DimensionChainWriter.CreateAll(doc, view, evaluations, logger, "Шаг 2d");
    }


    /// <summary>Кеш GetBoundarySegments/CalculateRoomCentroid: одна комната обычно даёт несколько цепочек (2c).</summary>
    public readonly record struct RoomBoundaryInfo(IList<IList<BoundarySegment>>? Loops, XYZ? Centroid);


    /// <summary>
    /// Отладка размещения: рисует DimensionLine каждой цепочки DetailLine с цветом по помещению;
    /// цепочки, слитые cross-room merge (2c', Rooms.Count &gt; 1) — единым <see cref="PlanDebugLineHelper.MergedRoomColor"/>.
    /// </summary>
    public static int DrawDebugLines(Document doc, View view, IReadOnlyList<RoomLine> chains, ILogger? logger = null)
    {
        logger?.LogInformation("Шаг 2d debug: линии размещения, цепочек={Total}", chains.Count);

        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(chains);

        int drawn = 0;

        for (int index = 0; index < chains.Count; index++)
        {
            RoomLine chain = chains[index];

            if (!TryBuildDimensionLine(view, chain, out Line dimLine))
            {
                continue;
            }

            logger?.LogDebug(
                "Цепочка debug #{Index}: L={LengthMm:F0} mm, perp={PerpMm:F0} mm, room={RoomNumber} ({RoomId}), merged={MergedRooms}",
                index,
                UnitManager.FootToMm(dimLine.Length),
                UnitManager.FootToMm(chain.MergedPerpOffset),
                chain.Rooms[0].Number,
                chain.Rooms[0].Id,
                chain.Rooms.Count);

            int roomIndex = roomOrder[chain.Rooms[0].Id];
            Color color = chain.Rooms.Count > 1
                ? PlanDebugLineHelper.MergedRoomColor
                : PlanDebugLineHelper.GetRoomColor(roomIndex);

            if (PlanDebugLineHelper.TryDraw(doc, view, dimLine, color, PlanDebugLineHelper.DefaultWeight, logger, "Комната debug"))
            {
                drawn++;
            }
        }

        logger?.LogInformation("Шаг 2d debug: нарисовано {Drawn} из {Total} линий комнат", drawn, chains.Count);

        if (drawn == 0 && chains.Count > 0)
        {
            logger?.LogWarning("Все отладочные линии комнат отклонены DetailLine API — см. «Диагноз #N» выше");
        }

        return drawn;
    }


    private static Dictionary<ElementId, int> BuildRoomOrder(IReadOnlyList<RoomLine> chains)
    {
        var roomOrder = new Dictionary<ElementId, int>();

        foreach (RoomLine chain in chains)
        {
            if (chain.Rooms.Count == 0)
            {
                continue;
            }

            ElementId roomId = chain.Rooms[0].Id;

            if (!roomOrder.ContainsKey(roomId))
            {
                roomOrder[roomId] = roomOrder.Count;
            }
        }

        return roomOrder;
    }


    public static DimensionChainEvaluation EvaluateChain(
        Document doc,
        View view,
        RoomLine mergedLine,
        int chainIndex,
        Dictionary<ElementId, RoomBoundaryInfo> roomBoundaryCache,
        ILogger? logger)
    {
        if (!TryBuildDimensionLine(view, mergedLine, out Line dimLine))
        {
            logger?.LogDebug("Цепочка #{Index}: нулевая длина", chainIndex);
            return DimensionChainWriter.ZeroLength();
        }

        double lengthMm = UnitManager.FootToMm(dimLine.Length);
        ReferenceArray references = CollectReferences(doc, mergedLine, roomBoundaryCache, logger);

        LogChainSummary(chainIndex, mergedLine, lengthMm, references.Size, logger);

        if (!DimensionChainWriter.HasMinimumReferences(references.Size))
        {
            return DimensionChainWriter.FewReferences(dimLine, references, lengthMm);
        }

        return DimensionChainWriter.Ready(dimLine, references, lengthMm);
    }


    private static void LogChainSummary(int chainIndex, RoomLine mergedLine, double lengthMm, int refCount, ILogger? logger)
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
    public static bool TryBuildDimensionLine(View view, RoomLine mergedLine, out Line dimLine)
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

        // Padding по along = EndpointGap: фильтр стен в AddPerpendicularWallReferences допускает
        // перпендикулярные стены в зоне gap ЗА границами AlongMin/AlongMax. Без padding размерная
        // линия (bounded) не дотягивается до граней этих крайних стен → Face.Intersect == Disjoint.
        // Аналогично PerimeterDimensionService, где линия строится с padding = endpointGap.
        double padding = _endpointGap;

        XYZ start = (direction * (mergedLine.AlongMin - padding)) + (normal * mergedLine.MergedPerpOffset) + (XYZ.BasisZ * elevation);
        XYZ end = (direction * (mergedLine.AlongMax + padding)) + (normal * mergedLine.MergedPerpOffset) + (XYZ.BasisZ * elevation);

        dimLine = Line.CreateBound(start, end);
        return true;
    }


    private static ReferenceArray CollectReferences(
        Document doc,
        RoomLine mergedLine,
        Dictionary<ElementId, RoomBoundaryInfo> roomBoundaryCache,
        ILogger? logger)
    {
        var entries = new List<(Reference Reference, double Projection)>();
        var seenWalls = new HashSet<ElementId>();
        XYZ direction = mergedLine.Direction;

        int perpAdded = AddPerpendicularWallReferences(doc, mergedLine, direction, entries, seenWalls, roomBoundaryCache, logger);

        logger?.LogDebug("Refs: perp={Perp}, total={Total}", perpAdded, entries.Count);

        entries.Sort((left, right) => left.Projection.CompareTo(right.Projection));

        ReferenceArray references = new();

        foreach ((Reference reference, _) in entries)
        {
            references.Append(reference);
        }

        return references;
    }


    private static int AddPerpendicularWallReferences(
        Document doc,
        RoomLine mergedLine,
        XYZ direction,
        List<(Reference Reference, double Projection)> entries,
        HashSet<ElementId> seenWalls,
        Dictionary<ElementId, RoomBoundaryInfo> roomBoundaryCache,
        ILogger? logger)
    {
        int added = 0;

        foreach (Room room in mergedLine.Rooms)
        {
            if (!roomBoundaryCache.TryGetValue(room.Id, out RoomBoundaryInfo info))
            {
                IList<IList<BoundarySegment>>? boundaryLoops = room.GetBoundarySegments(_boundaryOptions);
                XYZ? centroid = boundaryLoops is null ? null : GeometryHelper.CalculateRoomCentroid(room);
                info = new RoomBoundaryInfo(boundaryLoops, centroid);
                roomBoundaryCache[room.Id] = info;
            }

            if (info.Loops is not { } loops || info.Centroid is not { } roomCentroid)
            {
                continue;
            }

            foreach (IList<BoundarySegment> loop in loops)
            {
                foreach (BoundarySegment boundarySegment in loop)
                {
                    if (boundarySegment.ElementId == ElementId.InvalidElementId)
                    {
                        continue;
                    }

                    Element? element = doc.GetElement(boundarySegment.ElementId);

                    if (element is not Wall wall || seenWalls.Contains(wall.Id))
                    {
                        continue;
                    }

                    if (wall.Location is not LocationCurve { Curve: Line wallLine })
                    {
                        continue;
                    }

                    XYZ wallDirection = wallLine.Direction.Normalize();

                    if (!VectorHelper.IsPerpendicular(wallDirection, direction))
                    {
                        continue;
                    }

                    XYZ start = wallLine.GetEndPoint(0);
                    XYZ end = wallLine.GetEndPoint(1);
                    double wallAlongMin = Math.Min(start.DotProduct(direction), end.DotProduct(direction));
                    double wallAlongMax = Math.Max(start.DotProduct(direction), end.DotProduct(direction));

                    if (wallAlongMax < mergedLine.AlongMin - _endpointGap ||
                        wallAlongMin > mergedLine.AlongMax + _endpointGap)
                    {
                        continue;
                    }

                    if (!TryPickInteriorFace(wall, roomCentroid, direction, out Reference? faceReference, out _))
                    {
                        logger?.LogDebug("Wall {WallId}: perp face не найдена", wall.Id);
                        continue;
                    }

                    seenWalls.Add(wall.Id);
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
