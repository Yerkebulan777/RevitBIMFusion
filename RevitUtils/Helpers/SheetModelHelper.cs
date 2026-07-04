using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using Nice3point.Revit.Extensions;
using RevitUtils.Models;

namespace RevitUtils.Helpers;

public static class SheetModelHelper
{
    /// <summary>Получает модели листов для последующей печати.</summary>
    public static IEnumerable<SheetModel> GetSheetModels(Document doc)
    {
        var organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);

        Dictionary<ElementId, FamilyInstance> titleBlocksBySheetId = GetTitleBlocksBySheetId(doc);

        IEnumerable<ViewSheet> validSheets = GetBrowserVisibleSheets(doc, organization);

        foreach (ViewSheet viewSheet in validSheets)
        {
            string sheetName = NormalizeSheetName(viewSheet.Name);
            string sheetNumber = viewSheet.SheetNumber;

            if (titleBlocksBySheetId.TryGetValue(viewSheet.Id, out FamilyInstance? titleBlock))
            {
                double widthInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_WIDTH).AsDouble());
                double heightInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_HEIGHT).AsDouble());

                IReadOnlyList<string> folderPath = GetOrganizationFolderPath(organization, viewSheet);

                string groupName = GetOrganizationGroupName(folderPath);

                if (IsValidSheetName(groupName, sheetName, sheetNumber))
                {
                    PageOrientationType orientation = GetOrientation(widthInMm, heightInMm);

                    yield return new SheetModel(viewSheet.Id)
                    {
                        SheetNumber = sheetNumber,
                        OrganizationGroupName = groupName,
                        Orientation = orientation,
                        HeightInMm = heightInMm,
                        WidthInMm = widthInMm,
                        SheetName = sheetName,
                    };
                }
            }

        }
    }

    /// <summary>Форматирует имя листа по заданным параметрам.</summary>
    public static string FormatSheetName(string projectName, string groupName, string sheetNumber, string viewSheetName)
    {
        string normalizedNumber = sheetNumber.ReplaceInvalidChars();

        string sheetTitle = string.IsNullOrWhiteSpace(groupName)
            ? $"{projectName} - Лист-{normalizedNumber} - {viewSheetName}"
            : $"{projectName} - Лист-{groupName}-{normalizedNumber} - {viewSheetName}";

        string sheetName = sheetTitle.NormalizeLength();
        return sheetName.ReplaceInvalidChars();
    }

    private static string NormalizeSheetName(string rawName)
    {
        return rawName.ReplaceInvalidChars().NormalizeLength();
    }

    private static IEnumerable<ViewSheet> GetBrowserVisibleSheets(Document doc, BrowserOrganization organization)
    {
        IEnumerable<ViewSheet> sheets = doc.CollectElements().OfClass<ViewSheet>().Cast<ViewSheet>()
            .Where(sheet => sheet.IsValidObject && sheet.CanBePrinted && !sheet.IsPlaceholder);

        return sheets.Where(sheet => organization.AreFiltersSatisfied(sheet.Id));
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


    private static IReadOnlyList<string> GetOrganizationFolderPath(BrowserOrganization organization, ViewSheet viewSheet)
    {
        List<string> folderPath = [];

        foreach (FolderItemInfo? folderInfo in organization.GetFolderItems(viewSheet.Id))
        {
            if (folderInfo?.IsValidObject == true)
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
        return folderPath.Count > 0
            ? string.Join(string.Empty, folderPath).ReplaceInvalidChars()
            : string.Empty;
    }

    private static bool IsValidSheetName(string groupName, string sheetName, string sheetNumber) => !string.IsNullOrWhiteSpace(sheetName) && !string.IsNullOrWhiteSpace(sheetNumber) && !groupName.Contains("#") && !sheetName.Contains("#");

    public static bool HasSheets(Document doc) => doc.CollectElements().OfClass<ViewSheet>().Any();

    /// <summary>Сортирует листы в порядке Project Browser.</summary>
    public static List<SheetModel> OrderByBrowser(Document doc, IReadOnlyCollection<SheetModel> sheets)
    {
        var sheetByViewId = sheets.ToDictionary(sheet => sheet.SheetId);

        var viewSheets = sheets
            .Select(sheet => doc.GetElement(sheet.SheetId))
            .OfType<ViewSheet>()
            .ToList();

        IEnumerable<ViewSheet> orderedViews = doc.GetOrderedSheets(viewSheets, excludePlaceholders: false);

        return orderedViews.Select(view => sheetByViewId[view.Id]).ToList();
    }
}
