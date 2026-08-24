using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Стадия 02: одно решение RB на стену — on у утеплителя и видимых ≥ 100 мм, off у невидимых ≤ 100 мм.
// Только из открытой транзакции: оркестратор коммитит её (авто-regen помещений), читает IFC, откатывает группу.
internal static class RoomBoundingFilter
{
    public static void Apply(IList<Element> elements, ViewPlan view)
    {
        if (elements.Count == 0)
        {
            return;
        }

        Document doc = view.Document;

        foreach (Wall wall in EnumerateCandidates(elements, doc, view))
        {
            ApplyTo(wall, view);
        }
    }

    // Витраж/группа → skip; утеплитель → on; видимая ≥ 100 мм → on; невидимая 1…100 мм → off.
    private static void ApplyTo(Wall wall, View view)
    {
        string? modelGroup = BoundaryWeightResolver.GetModelGroup(wall);

        if (BoundaryWeightResolver.IsCurtain(wall, modelGroup))
        {
            return;
        }

        // Изменение члена группы вне Edit Group → Revit предлагает Ungroup.
        if (wall.GroupId != ElementId.InvalidElementId)
        {
            return;
        }

        Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
        if (param is null)
        {
            return;
        }

        if (modelGroup?.Contains(BoundaryWeightResolver.InsulationGroup) == true)
        {
            _ = param.Set(1);
            return;
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        bool visible = view.IsElementVisibleInView(wall);
        double thresholdMm = DimensionThresholds.RoomBoundingWallOnMinWidthMm;

        if (visible && widthMm >= thresholdMm)
        {
            _ = param.Set(1);
            return;
        }

        if (!visible && widthMm > 0 && widthMm <= thresholdMm && param.AsInteger() != 0)
        {
            _ = param.Set(0);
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
}
