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


    /// <summary>Отладка размещения: рисует DimensionLine каждой цепочки DetailLine с цветом по помещению.</summary>
    public static int DrawDebugLines(Document doc, View view, IReadOnlyList<RoomMergedLine> chains, ILogger? logger = null)
    {
        logger?.LogInformation("Шаг 2d debug: линии размещения, цепочек={Total}", chains.Count);

        Dictionary<ElementId, int> roomOrder = BuildRoomOrder(chains);

        int drawn = 0;

        for (int index = 0; index < chains.Count; index++)
        {
            RoomMergedLine chain = chains[index];

            if (!TryBuildDimensionLine(view, chain, out Line dimLine))
            {
                continue;
            }

            logger?.LogDebug(
                "Цепочка debug #{Index}: L={LengthMm:F0} mm, perp={PerpMm:F0} mm, room={RoomNumber} ({RoomId})",
                index,
                UnitManager.FootToMm(dimLine.Length),
                UnitManager.FootToMm(chain.MergedPerpOffset),
                chain.Rooms[0].Number,
                chain.Rooms[0].Id);

            DiagnoseReferences(doc, chain, dimLine, index, logger);

            int roomIndex = roomOrder[chain.Rooms[0].Id];
            Color color = PlanDebugLineHelper.GetRoomColor(roomIndex);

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


    /// <summary>
    /// Локальная диагностика line↔reference: разбивает причины invalid refs (notFace | disjoint | ok)
    /// рядом с построением линии, а не в писателе. Отделяет нюанс API (notFace) от геометрии (disjoint).
    /// </summary>
    private static void DiagnoseReferences(Document doc, RoomMergedLine chain, Line dimLine, int index, ILogger? logger)
    {
        ReferenceArray references = CollectReferences(doc, chain, logger);

        if (references.Size == 0)
        {
            return;
        }

        int ok = 0;
        int notFace = 0;
        int disjoint = 0;

        foreach (Reference reference in references)
        {
            if (doc.GetElement(reference) is not Element element)
            {
                notFace++;
                continue;
            }

            if (element.GetGeometryObjectFromReference(reference) is not Face face)
            {
                notFace++;
                continue;
            }

            SetComparisonResult result = face.Intersect(dimLine);

            if (result == SetComparisonResult.Disjoint)
            {
                disjoint++;
            }
            else
            {
                ok++;
            }
        }

        logger?.LogWarning(
            "Диагноз #{Index}: refs={Refs} (ok={Ok}, notFace={NotFace}, disjoint={Disjoint}), " +
            "Z={Z:F0} mm, L={LengthMm:F0} mm",
            index,
            references.Size,
            ok,
            notFace,
            disjoint,
            UnitManager.FootToMm(dimLine.GetEndPoint(0).Z),
            UnitManager.FootToMm(dimLine.Length));
    }


    private static Dictionary<ElementId, int> BuildRoomOrder(IReadOnlyList<RoomMergedLine> chains)
    {
        var roomOrder = new Dictionary<ElementId, int>();

        foreach (RoomMergedLine chain in chains)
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


    private static ReferenceArray CollectReferences(Document doc, RoomMergedLine mergedLine, ILogger? logger)
    {
        var entries = new List<(Reference Reference, double Projection)>();
        var seenWalls = new HashSet<ElementId>();
        XYZ direction = mergedLine.Direction;

        int perpAdded = AddPerpendicularWallReferences(doc, mergedLine, direction, entries, seenWalls, logger);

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

                    if (!VectorHelper.IsPerpendicular(wallDirection, direction))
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
