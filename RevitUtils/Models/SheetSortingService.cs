using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>Сортировка листов в порядке Project Browser через активную BrowserOrganization.</summary>
public static class SheetSortingService
{
    /// <summary>Возвращает листы, отсортированные как в Project Browser; без организации — по номеру и имени.</summary>
    public static IEnumerable<ViewSheet> GetOrderedSheets(this Document doc, List<ViewSheet> sheets, bool excludePlaceholders = true)
    {
        IEnumerable<ViewSheet> source = excludePlaceholders
            ? sheets.Where(sheet => !sheet.IsPlaceholder)
            : sheets;

        BrowserOrganization? organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);

        if (organization is null)
        {
            return source
                .OrderBy(sheet => sheet.SheetNumber, StringComparer.OrdinalIgnoreCase)
                .ThenBy(sheet => sheet.Name, StringComparer.OrdinalIgnoreCase);
        }

        var comparer = new SheetBrowserComparer(organization);

        return source.OrderBy(sheet => sheet, comparer);
    }
}
