using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using Nice3point.Revit.Extensions;
using RevitUtils.Models;
using System.Globalization;
using System.Text;

namespace RevitUtils.Helpers;

public static class SheetModelHelper
{
    private const decimal MaxValidSheetNumber = 1000m;
    private const NumberStyles SheetNumberStyles = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowDecimalPoint;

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
                        OrganizationGroupName = groupName,
                        SheetNumber = sheetNumber,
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
        string normalizedNumber = sheetNumber.GetSafeFileName();

        string sheetTitle = string.IsNullOrWhiteSpace(groupName)
            ? $"{projectName} - Лист-{normalizedNumber} - {viewSheetName}"
            : $"{projectName} - Лист-{groupName}-{normalizedNumber} - {viewSheetName}";

        string sheetName = sheetTitle.NormalizeLength();
        return sheetName.GetSafeFileName();
    }

    private static string NormalizeSheetName(string rawName) => rawName.GetSafeFileName().NormalizeLength();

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
            ? string.Join(string.Empty, folderPath).GetSafeFileName()
            : string.Empty;
    }

    private static bool IsValidSheetName(string groupName, string sheetName, string sheetNumber) =>
        !groupName.Contains('#')
        && !string.IsNullOrWhiteSpace(sheetName)
        && !string.IsNullOrWhiteSpace(sheetNumber)
        && IsValidSheetNumber(sheetNumber);


    private static bool IsValidSheetNumber(string sheetNumber)
    {
        var normalized = new StringBuilder(sheetNumber.Length);
        bool hasSeparator = false;
        bool hasDigit = false;

        foreach (char ch in sheetNumber.Trim())
        {
            if (char.IsDigit(ch))
            {
                hasDigit = true;
                _ = normalized.Append(ch);
            }
            else if (ch is '.' or ',')
            {
                if (hasSeparator)
                {
                    break;
                }

                hasSeparator = true;
                _ = normalized.Append('.');
            }
        }

        return hasDigit && decimal.TryParse(normalized.ToString(), SheetNumberStyles, CultureInfo.InvariantCulture, out decimal number) && number < MaxValidSheetNumber;
    }

    public static bool HasSheets(Document doc) => doc.CollectElements().OfClass<ViewSheet>().Any();

    /// <summary>Сортирует листы в порядке Project Browser.</summary>
    public static List<SheetModel> OrderByBrowser(Document doc, IReadOnlyCollection<SheetModel> sheets)
    {
        var sheetByViewId = sheets.ToDictionary(sheet => sheet.SheetId);

        var viewSheets = sheets
            .Select(sheet => doc.GetElement(sheet.SheetId))
            .OfType<ViewSheet>()
            .ToList();

        IEnumerable<ViewSheet> orderedViews = OrderSheetsByBrowser(doc, viewSheets, excludePlaceholders: false);

        return orderedViews.Select(view => sheetByViewId[view.Id]).ToList();
    }


    private static IEnumerable<ViewSheet> OrderSheetsByBrowser(Document doc, List<ViewSheet> sheets, bool excludePlaceholders)
    {
        List<ViewSheet> source = excludePlaceholders
            ? [.. sheets.Where(sheet => !sheet.IsPlaceholder)]
            : sheets;

        BrowserOrganization? organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);

        if (organization is null)
        {
            return source
                .OrderBy(sheet => sheet.SheetNumber, StringComparer.OrdinalIgnoreCase)
                .ThenBy(sheet => sheet.Name, StringComparer.OrdinalIgnoreCase);
        }

        var comparer = new SheetBrowserComparer(organization, source);
        return source.OrderBy(sheet => sheet, comparer);
    }
}
