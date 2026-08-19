using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using Microsoft.Extensions.Logging;

namespace ColumnDimensionModule.Services;

/// <summary>Сбор несущих колонн для образмеривания: видимые на виде / выбранные / выбор вручную.</summary>
internal static class ColumnSelectionService
{
    /// <summary>Возвращает список колонн; null — пользователь отменил ручной выбор.</summary>
    public static List<FamilyInstance>? CollectColumns(Document doc, Selection selection, bool visibleInView, ILogger logger)
    {
        if (visibleInView)
        {
            return new FilteredElementCollector(doc, doc.ActiveView.Id)
                .OfCategory(BuiltInCategory.OST_StructuralColumns)
                .WhereElementIsNotElementType()
                .Cast<FamilyInstance>()
                .Where(column => column.HandOrientation is not null)
                .ToList();
        }

        List<FamilyInstance> columns = GetColumnsFromSelection(doc, selection);
        if (columns.Count == 0)
        {
            return PickColumns(doc, selection, logger);
        }

        return columns;
    }

    private static List<FamilyInstance> GetColumnsFromSelection(Document doc, Selection selection)
    {
        var columns = new List<FamilyInstance>();

        foreach (ElementId elementId in selection.GetElementIds())
        {
            Element element = doc.GetElement(elementId);
            // WHY: сравнение через == ElementId: IntegerValue удалён из Revit 2026 (64-битные id).
            if (element is FamilyInstance instance
                && instance.Category is not null
                && instance.Category.Id == new ElementId(BuiltInCategory.OST_StructuralColumns))
            {
                columns.Add(instance);
            }
        }

        return columns;
    }

    private static List<FamilyInstance>? PickColumns(Document doc, Selection selection, ILogger logger)
    {
        IList<Reference> references;

        try
        {
            references = selection.PickObjects(
                ObjectType.Element,
                new ColumnSelectionFilter(),
                "Выберите несущие колонны!");
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Выбор колонн отменён пользователем");
            return null;
        }

        var columns = new List<FamilyInstance>();
        foreach (Reference reference in references)
        {
            if (doc.GetElement(reference) is FamilyInstance instance)
            {
                columns.Add(instance);
            }
        }

        return columns;
    }
}
