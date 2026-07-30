using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 1.5: фильтрация Room Bounding стен по толщине до просчёта границ помещений.
/// Стены тоньше <see cref="PlanDimensionThresholds.RoomBoundingWallMinWidthMm"/> — Room Bounding выкл,
/// толще или равно порогу — вкл. Витражи (WallKind.Curtain) не трогаются: не фильтруются и не включаются.
/// Отдельная транзакция-Commit — модель пользователя изменяется (см. AutoDimension.md, шаг 1.5).
/// </summary>
public static class RoomBoundingFilter
{
    private static readonly double _minWidthFoot =
        UnitManager.MmToFoot(PlanDimensionThresholds.RoomBoundingWallMinWidthMm);

    /// <summary>Меняет WALL_ATTR_ROOM_BOUNDING по толщине. Возвращает число изменённых стен.</summary>
    public static int Apply(IEnumerable<Element> elements, Document doc, ILogger? logger = null)
    {
        int thick = 0;
        int thin = 0;
        int curtain = 0;
        int unchanged = 0;
        var pending = new List<(Wall Wall, bool Want)>();

        foreach (Element element in elements)
        {
            if (element is not Wall wall)
            {
                continue;
            }

            if (wall.WallType?.Kind == WallKind.Curtain)
            {
                curtain++;
                continue;
            }

            Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);

            if (param is null)
            {
                unchanged++;
                continue;
            }

            bool want = wall.Width >= _minWidthFoot;

            if (want)
            {
                thick++;
            }
            else
            {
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

                        if (param is not null)
                        {
                            param.Set(want ? 1 : 0);
                        }
                    }

                    doc.Regenerate();
                },
                logger);
        }

        logger?.LogInformation(
            "Шаг 1.5: Room Bounding — изменено {Changed} (толстых {Thick}, тонких {Thin} < {MinMm} мм), " +
            "без изменений {Unchanged}, витражей {Curtain} (skip)",
            changed,
            thick,
            thin,
            PlanDimensionThresholds.RoomBoundingWallMinWidthMm,
            unchanged,
            curtain);

        return changed;
    }
}
