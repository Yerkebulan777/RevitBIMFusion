using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Стадия 02: RB on у утеплителя и видимых ≥ 100 мм. Off не ставится — иначе regen сливает комнаты.
// Оркестратор коммитит TX только если есть стены, которым ещё нужно on; on остаётся в модели.
internal static class RoomBoundingFilter
{
    public static IReadOnlyList<Wall> CollectPending(IList<Element> elements, ViewPlan view)
    {
        if (elements.Count == 0)
        {
            return [];
        }

        Document doc = view.Document;
        var pending = new List<Wall>();
        foreach (Wall wall in EnumerateCandidates(elements, doc, view))
        {
            if (ShouldEnable(wall, view))
            {
                pending.Add(wall);
            }
        }

        return pending;
    }

    public static void Enable(IReadOnlyList<Wall> walls)
    {
        foreach (Wall wall in walls)
        {
            Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
            _ = param?.Set(1);
        }
    }

    // Витраж/группа → skip; уже on → skip; утеплитель → on; видимая ≥ 100 мм → on.
    private static bool ShouldEnable(Wall wall, View view)
    {
        string? modelGroup = BoundaryWeightResolver.GetModelGroup(wall);

        if (BoundaryWeightResolver.IsCurtain(wall, modelGroup))
        {
            return false;
        }

        // Изменение члена группы вне Edit Group → Revit предлагает Ungroup.
        if (wall.GroupId != ElementId.InvalidElementId)
        {
            return false;
        }

        Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
        if (param is null || param.AsInteger() == 1)
        {
            return false;
        }

        if (modelGroup?.Contains(BoundaryWeightResolver.InsulationGroup) == true)
        {
            return true;
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        bool visible = view.IsElementVisibleInView(wall);
        double thresholdMm = DimensionThresholds.RoomBoundingWallOnMinWidthMm;
        return visible && widthMm >= thresholdMm;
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

        using FilteredElementCollector collector = doc.CollectElements();
        foreach (Wall wall in collector
            .OfClass(typeof(Wall))
            .WhereElementIsNotElementType()
            .WherePasses(new ElementLevelFilter(view.GenLevel.Id))
            .Cast<Wall>())
        {
            if (seen.Add(wall.Id))
            {
                yield return wall;
            }
        }
    }
}
