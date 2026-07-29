using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace RevitUtils.Models;

/// <summary>Параметры выбора стороны объединённой линии — внутрь помещения (IsPointInRoom).</summary>
public sealed record RoomSideMergeOptions<T>(
    Func<T, Room> GetRoom,
    Func<T, XYZ?>? GetCentroidHint = null,
    double RoomInteriorStepMm = 50.0,
    double RoomPolygonProbeMm = 150.0);
