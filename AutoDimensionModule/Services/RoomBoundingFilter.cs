using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Стадия 02: одно решение RB на стену — on у утеплителя и видимых ≥ 100 мм, off у невидимых ≤ 100 мм.
// Только из открытой транзакции: оркестратор коммитит её (авто-regen помещений), читает IFC, откатывает группу.
internal static class RoomBoundingFilter
{
    public static void Apply(IList<Element> elements, ViewPlan view, DimLog log)
    {
        if (elements.Count == 0)
        {
            return;
        }

        Document doc = view.Document;
        var stats = new Stats();

        foreach (Wall wall in EnumerateCandidates(elements, doc, view))
        {
            ApplyTo(wall, view, stats);
        }

        log.Logger?.LogDebug(
            "RB enabled {Enabled}: thick {Thick}, insulation {Insulation}; disabled {Disabled} thin-hidden; curtain {Curtain}, grouped {Grouped}",
            stats._enabled,
            stats._thick,
            stats._insulation,
            stats._disabled,
            stats._curtain,
            stats._grouped);
    }

    // Витраж/группа → skip; утеплитель → on; видимая ≥ 100 мм → on; невидимая 1…100 мм → off.
    private static void ApplyTo(Wall wall, View view, Stats stats)
    {
        string? modelGroup = BoundaryWeightResolver.GetModelGroup(wall);

        if (BoundaryWeightResolver.IsCurtain(wall, modelGroup))
        {
            stats._curtain++;
            return;
        }

        // Изменение члена группы вне Edit Group → Revit предлагает Ungroup.
        if (wall.GroupId != ElementId.InvalidElementId)
        {
            stats._grouped++;
            return;
        }

        Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
        if (param is null)
        {
            return;
        }

        if (modelGroup?.Contains(BoundaryWeightResolver.InsulationGroup) == true)
        {
            stats._insulation++;
            if (param.Set(1))
            {
                stats._enabled++;
            }

            return;
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        bool visible = view.IsElementVisibleInView(wall);
        double thresholdMm = DimensionThresholds.RoomBoundingWallOnMinWidthMm;

        if (visible && widthMm >= thresholdMm)
        {
            stats._thick++;
            if (param.Set(1))
            {
                stats._enabled++;
            }

            return;
        }

        if (!visible && widthMm > 0 && widthMm <= thresholdMm && param.AsInteger() != 0)
        {
            if (param.Set(0))
            {
                stats._disabled++;
            }

            return;
        }
    }

    // collected (шаблон снят) ∪ стены уровня.
    private static IEnumerable<Wall> EnumerateCandidates(IList<Element> elements, Document doc, ViewPlan view)
    {
        var seen = new HashSet<ElementId>();

        foreach (Element element in elements)
        {
            if (element is Wall wall && seen.Add(wall.Id))
            {
                yield return wall;
            }
        }

        if (view.GenLevel is null)
        {
            yield break;
        }

        foreach (Element element in new FilteredElementCollector(doc)
            .OfClass(typeof(Wall))
            .WhereElementIsNotElementType()
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id)))
        {
            if (element is Wall wall && seen.Add(wall.Id))
            {
                yield return wall;
            }
        }
    }

    private sealed class Stats
    {
        public int _enabled;
        public int _disabled;
        public int _thick;
        public int _insulation;
        public int _curtain;
        public int _grouped;
    }
}
