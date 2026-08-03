using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 1.5: фильтрация Room Bounding стен по толщине до просчёта границ помещений.
/// &lt; <see cref="DimensionThresholds.RoomBoundingWallMinWidthMm"/> — off;
/// &gt; порога — on; ≈ порога — не трогать.
/// Утеплитель (<see cref="WallInsulationHelper"/>) — всегда on.
/// Витражи (WallKind.Curtain) не трогаются.
/// Отдельная транзакция-Commit — модель пользователя изменяется (см. AutoDimension.md, шаг 1.5).
/// </summary>
public static class RoomBoundingFilter
{
    private static readonly double _minWidthFoot = UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallMinWidthMm);
    private static readonly double _widthEqualityToleranceFoot = UnitManager.MmToFoot(DimensionThresholds.WallWidthEqualityToleranceMm);

    /// <summary>
    /// Меняет WALL_ATTR_ROOM_BOUNDING по толщине. Возвращает число изменённых стен.
    /// </summary>
    public static int Apply(IEnumerable<Element> elements, Document doc, ILogger? logger = null)
    {
        int thick = 0;
        int thin = 0;
        int curtain = 0;
        int unchanged = 0;
        int insulation = 0;
        int exactThreshold = 0;

        var pending = new List<(Wall Wall, bool Want)>();

        foreach (Element element in elements)
        {
            if (element is Wall wall)
            {
                if (wall.WallType?.Kind == WallKind.Curtain)
                {
                    curtain++;
                    continue;
                }

                Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);

                if (param is not null)
                {
                    bool want;

                    if (WallInsulationHelper.IsInsulationWall(wall))
                    {
                        want = true;
                        insulation++;
                    }
                    else if (Math.Abs(wall.Width - _minWidthFoot) < _widthEqualityToleranceFoot)
                    {
                        exactThreshold++;
                        unchanged++;
                        continue;
                    }
                    else if (wall.Width > _minWidthFoot)
                    {
                        want = true;
                        thick++;
                    }
                    else
                    {
                        want = false;
                        thin++;
                    }

                    if (param.AsInteger() != (want ? 1 : 0))
                    {
                        pending.Add((wall, want));
                    }
                    else
                    {
                        unchanged++;
                    }
                }
            }
        }

        int changed = pending.Count;

        if (changed > 0)
        {
            _ = TransactionHelper.CreateTransaction(
                doc,
                "Apply room-bounding wall filter",
                () =>
                {
                    foreach ((Wall wall, bool want) in pending)
                    {
                        Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);

                        _ = param?.Set(want ? 1 : 0);
                    }

                    doc.Regenerate();
                },
                logger);
        }

        logger?.LogInformation(
            "Шаг 1.5: Room Bounding — изменено {Changed} (толстых {Thick} > {MinMm} мм, тонких {Thin}, " +
            "утеплитель {Insulation}, ≈порог {ExactThreshold} skip), без изменений {Unchanged}, витражей {Curtain} (skip)",
            changed,
            thick,
            DimensionThresholds.RoomBoundingWallMinWidthMm,
            thin,
            insulation,
            exactThreshold,
            unchanged,
            curtain);

        return changed;
    }
}
