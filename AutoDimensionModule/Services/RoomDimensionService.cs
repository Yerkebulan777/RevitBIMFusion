using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;



namespace AutoDimensionModule.Services;



/// <summary>

/// Шаг 2d конвейера: построение линии размера → сбор ссылок → создание Dimension (или DetailLine в отладке).

/// </summary>

public static class RoomDimensionService

{

    /// <summary>Временный режим отладки: рисовать DetailLine вместо NewDimension.</summary>
    public static bool UseDebugLines { get; set; } = true;



    private const int MinReferences = 2;

    private const double EndpointGapMm = 200.0;

    private const double PerpendicularTolerance = 1e-6;



    private static readonly double _endpointGap = UnitManager.MmToFoot(EndpointGapMm);



    private static readonly SpatialElementBoundaryOptions _boundaryOptions = new()
    {

        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish,

    };



    private enum ChainSkipReason
    {

        Success,

        ZeroLength,

        FewReferences,

        ApiFailed,

    }



    public static int CreateChains(Document doc, View view, IReadOnlyList<RoomMergedOffsetLine> mergedLines, ILogger? logger = null)
    {

        int created = 0;

        int skippedFewRefs = 0;

        int skippedZeroLength = 0;

        int skippedApi = 0;



        logger?.LogInformation(

            "Шаг 2d: {Mode}, цепочек={Total}",

            UseDebugLines ? "отладочные линии" : "размеры",

            mergedLines.Count);



        for (int idx = 0; idx < mergedLines.Count; idx++)

        {

            RoomMergedOffsetLine mergedLine = mergedLines[idx];



            switch (TryCreateChain(doc, view, mergedLine, idx, logger))
            {

                case ChainSkipReason.ZeroLength:

                    skippedZeroLength++;

                    break;

                case ChainSkipReason.FewReferences:

                    skippedFewRefs++;

                    break;

                case ChainSkipReason.ApiFailed:

                    skippedApi++;

                    break;

                default:

                    created++;

                    break;

            }
        }



        logger?.LogInformation(

            "Шаг 2d итог: {Created}/{Total}",

            created,

            mergedLines.Count);



        if (skippedFewRefs + skippedZeroLength + skippedApi > 0)
        {

            logger?.LogWarning(

                "Пропуск: длина=0={ZeroLength}, refs<{MinReferences}={FewRefs}, API={ApiFailed}",

                skippedZeroLength,

                MinReferences,

                skippedFewRefs,

                skippedApi);

        }



        return created;

    }





    private static ChainSkipReason TryCreateChain(

        Document doc,

        View view,

        RoomMergedOffsetLine mergedLine,

        int chainIndex,

        ILogger? logger)

    {

        if (!TryBuildDimensionLine(view, mergedLine, out Line dimLine))

        {

            logger?.LogDebug("Цепочка #{Index}: нулевая длина", chainIndex);

            return ChainSkipReason.ZeroLength;

        }



        ReferenceArray references = CollectReferences(doc, mergedLine, logger);



        double lengthMm = UnitManager.FootToMm(dimLine.Length);

        LogChainSummary(chainIndex, mergedLine, lengthMm, references.Size, logger);



        if (references.Size < MinReferences)

        {

            return ChainSkipReason.FewReferences;

        }



        if (UseDebugLines)

        {

            return DrawDebugLine(doc, view, dimLine, chainIndex, logger)

                ? ChainSkipReason.Success

                : ChainSkipReason.ApiFailed;

        }



        try

        {

            _ = doc.Create.NewDimension(view, dimLine, references);

        }

        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)

        {

            logger?.LogWarning(

                ex,

                "Цепочка #{Index}: NewDimension failed, refs={Refs}, L={LengthMm:F0} mm",

                chainIndex,

                references.Size,

                lengthMm);

            return ChainSkipReason.ApiFailed;

        }



        return ChainSkipReason.Success;

    }





    private static void LogChainSummary(

        int chainIndex,

        RoomMergedOffsetLine mergedLine,

        double lengthMm,

        int refCount,

        ILogger? logger)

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





    private static bool DrawDebugLine(Document doc, View view, Line dimLine, int chainIndex, ILogger? logger)

    {

        try

        {

            _ = doc.Create.NewDetailCurve(view, dimLine);

            return true;

        }

        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)

        {

            logger?.LogWarning(ex, "Цепочка #{Index}: DetailLine failed", chainIndex);

            return false;

        }

    }





    /// <summary>Восстанавливает мировую линию из (along, perp) базиса direction × inwardNormal.</summary>

    public static bool TryBuildDimensionLine(View view, RoomMergedOffsetLine mergedLine, out Line dimLine)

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





    private static ReferenceArray CollectReferences(Document doc, RoomMergedOffsetLine mergedLine, ILogger? logger)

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

        RoomMergedOffsetLine mergedLine,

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

                _ = seenWalls.Remove(wall.Id);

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

        RoomMergedOffsetLine mergedLine,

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

                        _ = seenWalls.Remove(wall.Id);

                        continue;

                    }



                    XYZ wallDirection = wallLine.Direction.Normalize();



                    if (!VectorHelper.IsPerpendicular(wallDirection, direction, PerpendicularTolerance))

                    {

                        _ = seenWalls.Remove(wall.Id);

                        continue;

                    }



                    XYZ start = wallLine.GetEndPoint(0);

                    XYZ end = wallLine.GetEndPoint(1);

                    double wallAlongMin = Math.Min(start.DotProduct(direction), end.DotProduct(direction));

                    double wallAlongMax = Math.Max(start.DotProduct(direction), end.DotProduct(direction));



                    if (wallAlongMax < mergedLine.AlongMin - _endpointGap ||

                        wallAlongMin > mergedLine.AlongMax + _endpointGap)

                    {

                        _ = seenWalls.Remove(wall.Id);

                        continue;

                    }



                    if (!TryPickInteriorFace(wall, roomCentroid, direction, out Reference? faceReference, out _))

                    {

                        _ = seenWalls.Remove(wall.Id);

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



        XYZ mid = wallLine.Evaluate(0.5, true);

        XYZ toRoom = roomCentroid - mid;

        bool roomOnOrientationSide = wall.Orientation.DotProduct(toRoom) >= 0;



        ShellLayerType preferredLayer = roomOnOrientationSide

            ? ShellLayerType.Exterior

            : ShellLayerType.Interior;



        ShellLayerType fallbackLayer = roomOnOrientationSide

            ? ShellLayerType.Interior

            : ShellLayerType.Exterior;



        return TryFirstFace(wall, preferredLayer, sortDirection, wallLine, out faceReference, out projection) || TryFirstFace(wall, fallbackLayer, sortDirection, wallLine, out faceReference, out projection);

    }





    private static bool TryFirstFace(

        Wall wall,

        ShellLayerType layer,

        XYZ sortDirection,

        Line wallLine,

        out Reference faceReference,

        out double projection)

    {

        faceReference = null!;

        projection = 0;



        IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, layer);



        if (faces.Count == 0)

        {

            return false;

        }



        XYZ start = wallLine.GetEndPoint(0);

        XYZ end = wallLine.GetEndPoint(1);

        projection = Math.Min(start.DotProduct(sortDirection), end.DotProduct(sortDirection));

        faceReference = faces[0];

        return true;

    }

}

