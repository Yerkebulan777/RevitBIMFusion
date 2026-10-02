using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

// После Id, до размеров. Те же грани, что уйдут в NewDimension. Линии не двигает.
internal static class SharedReferenceDuplicateStage
{
    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) Mark(
        View view,
        List<DimLine> rooms,
        List<DimLine> perimeter,
        PlanLineDimensioner.GeometryCache cache)
    {
        DimLine[] lines = [.. rooms, .. perimeter];
        var references = new DimensionReferenceCounter(view, cache);
        var ids = new long[lines.Length][];
        var faces = new string[lines.Length][];
        for (int i = 0; i < lines.Length; i++)
        {
            ids[i] = [.. RoomLineDimensionIdCollector.CollectBoundElementIds(lines[i])];
            faces[i] = [.. references.Faces(lines[i]).Select(face => face.Reference.ConvertToStableRepresentation(view.Document))];
        }

        int[] counts = SharedReferenceDuplicates.Count(ids, faces);
        List<DimLine> markedRooms = Apply(rooms, counts, 0);
        List<DimLine> markedPerimeter = Apply(perimeter, counts, rooms.Count);
        DimLineJournal.Snap(DimLineStyles.DupRef, markedRooms, markedPerimeter);
        return (markedRooms, markedPerimeter);
    }

    private static List<DimLine> Apply(List<DimLine> lines, int[] counts, int offset)
    {
        var marked = new List<DimLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            int count = counts[offset + i];
            marked.Add(count == 0 ? lines[i] : lines[i] with { DuplicateFaces = count });
        }

        return marked;
    }
}
