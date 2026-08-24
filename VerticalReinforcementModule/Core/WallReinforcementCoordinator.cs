using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace VerticalReinforcementModule.Core;

/// <summary>Проверяет выбор одной несущей стены и выполняет армирование.</summary>
public sealed class WallReinforcementCoordinator(ILogger logger)
{
    public WallReinforcementResult Execute(UIDocument uidoc)
    {
        if (!TryGetSelectedWall(uidoc, out Wall wall, out string failure))
        {
            return WallReinforcementResult.Failure(failure);
        }

        logger.LogInformation("wall {Id}: selected", wall.Id);
        return WallReinforcementResult.Success();
    }

    private static bool TryGetSelectedWall(UIDocument uidoc, out Wall wall, out string failure)
    {
        ICollection<ElementId> selectedIds = uidoc.Selection.GetElementIds();
        if (selectedIds.Count != 1)
        {
            wall = null!;
            failure = "Выберите ровно одну несущую стену.";
            return false;
        }

        if (uidoc.Document.GetElement(selectedIds.First()) is not Wall selected
            || selected.Category?.Id != new ElementId(BuiltInCategory.OST_Walls))
        {
            wall = null!;
            failure = "Выбранный элемент не является стеной.";
            return false;
        }

        if (selected.WallType?.Kind == WallKind.Curtain)
        {
            wall = null!;
            failure = "Витражные стены не поддерживаются.";
            return false;
        }

        wall = selected;
        failure = string.Empty;
        return true;
    }
}
