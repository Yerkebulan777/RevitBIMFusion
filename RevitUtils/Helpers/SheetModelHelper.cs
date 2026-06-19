using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Models;
using System.Text;

namespace RevitUtils.Helpers;

public static class SheetModelHelper
{
    /// <summary>Получает и сортирует модели листов для последующей печати.</summary>
    public static List<SheetModel> GetSortedSheetModels(Document doc, out string errors, ILogger? logger = null)
    {
        StringBuilder errorBuilder = new();
        BrowserOrganization organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);
        bool isDescending = IsDescending(organization);

        List<SheetModel> sortedSheets = SortSheetModels(GetSheetModels(doc, organization, errorBuilder, isDescending), isDescending);

        if (logger?.IsEnabled(LogLevel.Debug) == true)
        {
            string currentGroup = string.Empty;

            foreach (SheetModel sheet in sortedSheets)
            {
                if (currentGroup != sheet.OrganizationGroupName)
                {
                    currentGroup = sheet.OrganizationGroupName;
                    logger.LogDebug("Группа листов: {Group}", currentGroup);
                }

                logger.LogDebug("Лист: {Number} - {Name} ({W}x{H})", sheet.SheetNumber, sheet.SheetName, sheet.WidthInMm, sheet.HeightInMm);
            }
        }

        errors = errorBuilder.ToString();
        return sortedSheets;
    }

    private static IEnumerable<SheetModel> GetSheetModels(Document doc, BrowserOrganization? organization, StringBuilder errors, bool isDescending)
    {
        int fallbackOrder = 0;
        Dictionary<ElementId, FamilyInstance> titleBlocksBySheetId = GetTitleBlocksBySheetId(doc);

        foreach (ViewSheet viewSheet in GetBrowserVisibleSheets(doc, organization))
        {
            string sheetNumber = viewSheet.SheetNumber;
            string sheetName = viewSheet.Name;

            if (!SheetValidation.HasRequiredSheetName(sheetNumber, sheetName, errors))
            {
                fallbackOrder++;
                continue;
            }

            FamilyInstance? titleBlock = titleBlocksBySheetId.TryGetValue(viewSheet.Id, out FamilyInstance? mappedTitleBlock)
                ? mappedTitleBlock
                : null;

            if (titleBlock != null)
            {
                double widthInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_WIDTH).AsDouble());
                double heightInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_HEIGHT).AsDouble());

                IReadOnlyList<string> folderPath = GetOrganizationFolderPath(organization, viewSheet);
                string groupName = GetOrganizationGroupName(folderPath);

                if (IsValidSheet(groupName, sheetName))
                {
                    yield return new SheetModel(viewSheet.Id)
                    {
                        SheetNumber = sheetNumber,
                        OrganizationGroupName = groupName,
                        BrowserSortKey = GetBrowserSortKey(organization, viewSheet, folderPath, fallbackOrder),
                        IsBrowserDescending = isDescending,
                        Orientation = GetOrientation(widthInMm, heightInMm),
                        HeightInMm = heightInMm,
                        WidthInMm = widthInMm,
                        SheetName = sheetName,
                    };
                }
            }

            fallbackOrder++;
        }
    }

    /// <summary>Сортирует модели листов в порядке браузера Revit.</summary>
    public static List<SheetModel> SortSheetModels(IEnumerable<SheetModel> sheetModels, bool descending = false)
    {
        return sheetModels == null
            ? throw new ArgumentNullException(nameof(sheetModels), "Sheet models collection cannot be null.")
            : SheetBrowserSorter.SortByBrowserOrder(sheetModels, sheet => sheet.GetEffectiveSortKey(), descending);
    }

    /// <summary>Форматирует имя листа по заданным параметрам.</summary>
    public static string FormatSheetName(string projectName, string groupName, string sheetNumber, string viewSheetName)
    {
        string normalizedNumber = NormalizeSheetNumber(sheetNumber);

        string sheetTitle = string.IsNullOrWhiteSpace(groupName)
            ? $"{projectName} - Лист-{normalizedNumber} - {viewSheetName}"
            : $"{projectName} - Лист-{groupName}-{normalizedNumber} - {viewSheetName}";

        return sheetTitle.NormalizeLength().ReplaceInvalidChars();
    }

    private static IEnumerable<ViewSheet> GetBrowserVisibleSheets(Document doc, BrowserOrganization? organization)
    {
        IEnumerable<ViewSheet> sheets = doc.CollectElements()
            .OfClass<ViewSheet>()
            .Cast<ViewSheet>()
            .Where(sheet => sheet.IsValidObject && sheet.CanBePrinted && !sheet.IsPlaceholder);

        return organization == null ? sheets : sheets.Where(sheet => organization.AreFiltersSatisfied(sheet.Id));
    }

    private static Dictionary<ElementId, FamilyInstance> GetTitleBlocksBySheetId(Document doc)
    {
        Dictionary<ElementId, FamilyInstance> titleBlocksBySheetId = [];

        FilteredElementCollector titleBlocks = doc.CollectElements()
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass<FamilyInstance>();

        foreach (Element element in titleBlocks)
        {
            if (element is FamilyInstance titleBlock)
            {
                ElementId ownerViewId = titleBlock.OwnerViewId;

                if (ownerViewId != ElementId.InvalidElementId)
                {
                    titleBlocksBySheetId[ownerViewId] = titleBlock;
                }
            }
        }

        return titleBlocksBySheetId;
    }


    private static PageOrientationType GetOrientation(double width, double height) => width > height ? PageOrientationType.Landscape : PageOrientationType.Portrait;


    private static IReadOnlyList<string> GetOrganizationFolderPath(BrowserOrganization? organization, ViewSheet viewSheet)
    {
        if (organization == null)
        {
            return [];
        }

        IList<FolderItemInfo> folderItems = organization.GetFolderItems(viewSheet.Id);

        if (folderItems.Count == 0)
        {
            return [];
        }

        List<string> folderPath = [];

        foreach (FolderItemInfo folderInfo in folderItems)
        {
            if (folderInfo != null && folderInfo.IsValidObject)
            {
                string folderName = folderInfo.Name;

                if (!string.IsNullOrWhiteSpace(folderName))
                {
                    folderPath.Add(folderName.Trim());
                }
            }
        }

        return folderPath;
    }

    private static string GetOrganizationGroupName(IReadOnlyList<string> folderPath)
    {
        if (folderPath.Count == 0)
        {
            return string.Empty;
        }

        int capacity = 0;
        foreach (string folderName in folderPath)
        {
            capacity += folderName.Length;
        }

        StringBuilder builder = new(capacity);

        foreach (string folderName in folderPath)
        {
            _ = builder.Append(folderName);
        }

        return builder.ToString().ReplaceInvalidChars();
    }

    private static SheetBrowserSortKey GetBrowserSortKey(
        BrowserOrganization? organization,
        ViewSheet viewSheet,
        IReadOnlyList<string> folderPath,
        int fallbackOrder)
    {
        if (organization == null)
        {
            return SheetBrowserSortKey.FromText(folderPath, viewSheet.SheetNumber, fallbackOrder);
        }

        ElementId sortingParameterId = GetSortingParameterId(organization);

        if (sortingParameterId == ElementId.InvalidElementId)
        {
            return SheetBrowserSortKey.FromText(folderPath, viewSheet.SheetNumber, fallbackOrder);
        }

        Parameter? parameter = GetParameterById(viewSheet, sortingParameterId);

        return parameter == null
            ? SheetBrowserSortKey.FromText(folderPath, viewSheet.SheetNumber, fallbackOrder)
            : parameter.StorageType switch
            {
                StorageType.Double => SheetBrowserSortKey.FromNumber(folderPath, parameter.AsDouble(), fallbackOrder),
                StorageType.Integer => SheetBrowserSortKey.FromNumber(folderPath, parameter.AsInteger(), fallbackOrder),
                StorageType.String => SheetBrowserSortKey.FromText(folderPath, parameter.AsString(), fallbackOrder),
                _ => SheetBrowserSortKey.FromText(folderPath, parameter.AsValueString(), fallbackOrder),
            };
    }

    private static ElementId GetSortingParameterId(BrowserOrganization organization) =>
        // WHY: BrowserOrganization.SortingParameterId устарел в Revit 2026 в пользу
        // getSortingParameterIdPath (возвращает массив ElementId для вложенных папок).
        // Новый метод имеет другую семантику и требует отдельного прохода миграции
        // с проверкой всех вызывающих мест. До миграции — оставляем deprecated свойство.
        organization.SortingParameterId;

    private static bool IsDescending(BrowserOrganization? organization) => organization?.SortingOrder == SortingOrder.Descending;

    private static Parameter? GetParameterById(Element element, ElementId parameterId)
    {
        foreach (Parameter parameter in element.GetOrderedParameters())
        {
            if (parameter.Id == parameterId)
            {
                return parameter;
            }
        }

        return null;
    }

    private static bool IsValidSheet(string groupName, string sheetName)
    {
        // Только проверка на пустое имя и символ # — остальные фильтры удалены намеренно.
        return !string.IsNullOrWhiteSpace(sheetName)
            && !groupName.Contains("#")
            && !sheetName.Contains("#");
    }

    public static bool HasSheets(Document doc) =>
        doc.CollectElements().OfClass<ViewSheet>().Any();

    private static string NormalizeSheetNumber(string inputSheetNumber) => inputSheetNumber.ReplaceInvalidChars().TrimStart('0').TrimEnd('.');
}
