using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class RoomDimensionService
{
    private const int MinReferences = 2;

    public static int CreateChains(
        Document doc,
        View view,
        IReadOnlyList<RoomMergedOffsetLine> mergedLines,
        ILogger? logger = null)
    {
        int created = 0;
        int skipped = 0;

        foreach (RoomMergedOffsetLine mergedLine in mergedLines)
        {
            if (TryCreateChain(doc, view, mergedLine, logger))
            {
                created++;
            }
            else
            {
                skipped++;
            }
        }

        if (skipped > 0)
        {
            logger?.LogWarning("Room dimensions skipped: {Skipped}", skipped);
        }

        return created;
    }


    private static bool TryCreateChain(
        Document doc,
        View view,
        RoomMergedOffsetLine mergedLine,
        ILogger? logger)
    {
        if (!TryBuildDimensionLine(view, mergedLine, out Line dimLine))
        {
            return false;
        }

        ReferenceArray references = CollectReferences(doc, mergedLine);

        if (references.Size < MinReferences)
        {
            logger?.LogDebug(
                "Room dimension skipped: {ReferenceCount} references (need {MinReferences}), along [{AlongMin:F2},{AlongMax:F2}]",
                references.Size,
                MinReferences,
                mergedLine.AlongMin,
                mergedLine.AlongMax);

            return false;
        }

        _ = doc.Create.NewDimension(view, dimLine, references);

        logger?.LogDebug(
            "Created room dimension: {ReferenceCount} refs, length {Length:F2} ft, rooms {RoomCount}",
            references.Size,
            dimLine.Length,
            mergedLine.Rooms.Count);

        return true;
    }


    private static bool TryBuildDimensionLine(View view, RoomMergedOffsetLine mergedLine, out Line dimLine)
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


    private static ReferenceArray CollectReferences(Document doc, RoomMergedOffsetLine mergedLine)
    {
        var entries = new List<(Reference Reference, double Projection)>();
        var seenWalls = new HashSet<ElementId>();
        XYZ direction = mergedLine.Direction;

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
                continue;
            }

            if (!VectorHelper.IsParallel(wallLine.Direction, direction))
            {
                continue;
            }

            XYZ roomCentroid = GeometryHelper.CalculateRoomCentroid(segmentRef.Room);

            if (!TryPickInteriorFace(wall, roomCentroid, out Reference? faceReference, out double projection))
            {
                continue;
            }

            entries.Add((faceReference, projection));
        }

        entries.Sort((left, right) => left.Projection.CompareTo(right.Projection));

        ReferenceArray references = new();

        foreach ((Reference reference, _) in entries)
        {
            references.Append(reference);
        }

        return references;
    }


    private static bool TryPickInteriorFace(
        Wall wall,
        XYZ roomCentroid,
        out Reference faceReference,
        out double projection)
    {
        faceReference = null!;
        projection = 0;

        if (wall.Location is not LocationCurve { Curve: Line wallLine })
        {
            return false;
        }

        XYZ direction = wallLine.Direction.Normalize();
        XYZ mid = wallLine.Evaluate(0.5, true);
        XYZ toRoom = roomCentroid - mid;
        bool roomOnOrientationSide = wall.Orientation.DotProduct(toRoom) >= 0;

        ShellLayerType preferredLayer = roomOnOrientationSide
            ? ShellLayerType.Exterior
            : ShellLayerType.Interior;

        ShellLayerType fallbackLayer = roomOnOrientationSide
            ? ShellLayerType.Interior
            : ShellLayerType.Exterior;

        if (TryFirstFace(wall, preferredLayer, direction, out faceReference, out projection))
        {
            return true;
        }

        return TryFirstFace(wall, fallbackLayer, direction, out faceReference, out projection);
    }


    private static bool TryFirstFace(
        Wall wall,
        ShellLayerType layer,
        XYZ direction,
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

        if (wall.Location is not LocationCurve { Curve: Line wallLine })
        {
            return false;
        }

        XYZ start = wallLine.GetEndPoint(0);
        XYZ end = wallLine.GetEndPoint(1);
        projection = Math.Min(start.DotProduct(direction), end.DotProduct(direction));
        faceReference = faces[0];
        return true;
    }
}
