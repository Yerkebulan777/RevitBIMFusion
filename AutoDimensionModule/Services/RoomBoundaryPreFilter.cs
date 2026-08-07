using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отсев сегментов до merge по доменным правилам; утеплитель — всегда оставить.</summary>
public static class RoomBoundaryPreFilter
{
    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);
    private static readonly ElementId _structuralColumnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    public sealed record Result(
        IReadOnlyList<RoomBoundarySegment> Segments,
        int FilteredSeparation,
        int FilteredColumn,
        int FilteredCurtain,
        int FilteredHidden,
        int FilteredThin,
        int FilteredTemporary);

    /// <summary>Фильтрует сырые сегменты до merge: утеплитель → иначе 6 правил отсева.</summary>
    public static Result Apply(
        IReadOnlyList<RoomBoundarySegment> segments,
        View view,
        Dictionary<ElementId, Element?> elementCache,
        ILogger? logger = null)
    {
        if (segments.Count == 0)
        {
            return new Result([], 0, 0, 0, 0, 0, 0);
        }

        Document doc = view.Document;

        var kept = new List<RoomBoundarySegment>(segments.Count);
        int separation = 0, column = 0, curtain = 0, hidden = 0, thin = 0, temporary = 0;

        foreach (RoomBoundarySegment segment in segments)
        {
            Element? element = RoomBoundaryCollector.GetCachedElement(segment.BoundaryElementId, doc, elementCache);

            // Утеплитель — глобальное исключение: всегда оставить, раньше любой проверки.
            if (element is Wall insulationWall && WallModelGroupHelper.IsInsulationWall(insulationWall))
            {
                kept.Add(segment);
                continue;
            }

            ElementId? categoryId = element?.Category?.Id;

            if (categoryId == _roomSeparationCategoryId)
            {
                separation++;
                logger?.LogDebug("Room {RoomNumber} ({RoomId}): линия разделения — отсеяна pre-merge", segment.Room.Number, segment.Room.Id);
                continue;
            }

            if (categoryId == _structuralColumnCategoryId)
            {
                column++;
                logger?.LogDebug("Room {RoomNumber} ({RoomId}): граница колонны {ElementId} — отсеяна pre-merge", segment.Room.Number, segment.Room.Id, segment.BoundaryElementId);
                continue;
            }

            if (element is Wall wall)
            {
                if (wall.WallType?.Kind == WallKind.Curtain)
                {
                    curtain++;
                    logger?.LogDebug("Room {RoomNumber} ({RoomId}): витраж {WallId} (WallKind.Curtain) — отсеян pre-merge", segment.Room.Number, segment.Room.Id, wall.Id);
                    continue;
                }

                if (wall.IsHidden(view))
                {
                    hidden++;
                    logger?.LogDebug("Room {RoomNumber} ({RoomId}): скрытая стена {WallId} — отсеяна pre-merge", segment.Room.Number, segment.Room.Id, wall.Id);
                    continue;
                }

                if (UnitManager.FootToWholeMm(wall.Width) < DimensionThresholds.RoomBoundingWallMinWidthMm)
                {
                    thin++;
                    logger?.LogDebug(
                        "Room {RoomNumber} ({RoomId}): тонкая стена {WallId} {WidthMm} мм < {MinMm} мм — отсеяна pre-merge",
                        segment.Room.Number,
                        segment.Room.Id,
                        wall.Id,
                        UnitManager.FootToWholeMm(wall.Width),
                        DimensionThresholds.RoomBoundingWallMinWidthMm);
                    continue;
                }

                if (WallModelGroupHelper.IsTemporaryStructureWall(wall))
                {
                    temporary++;
                    logger?.LogDebug("Room {RoomNumber} ({RoomId}): временная конструкция {WallId} — отсеяна pre-merge", segment.Room.Number, segment.Room.Id, wall.Id);
                    continue;
                }
            }

            kept.Add(segment);
        }

        return new Result(kept, separation, column, curtain, hidden, thin, temporary);
    }
}
