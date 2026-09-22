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
        
        List<(SheetModel Model, SheetBrowserSortKey Key)> collected = [];

        var keys = new SheetBrowserComparer(organization);

        foreach (ViewSheet viewSheet in GetBrowserVisibleSheets(doc, organization))
        {
            string sheetNumber = viewSheet.SheetNumber;

            if (string.IsNullOrWhiteSpace(sheetNumber) || !IsValidSheetNumber(sheetNumber))
            {
                continue;
            }

            IReadOnlyList<string>? folderPath = GetOrganizationFolderPath(organization, viewSheet);

            if (folderPath is null)
            {
                continue;
            }

            if (!titleBlocksBySheetId.TryGetValue(viewSheet.Id, out FamilyInstance? titleBlock))
            {
                continue;
            }

            string sheetName = NormalizeSheetName(viewSheet.Name);

            if (string.IsNullOrWhiteSpace(sheetName))
            {
                continue;
            }

            double widthInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_WIDTH).AsDouble());
            double heightInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_HEIGHT).AsDouble());

            collected.Add((new SheetModel(viewSheet.Id)
            {
                OrganizationGroupName = folderPath.Count > 0
                    ? string.Join(string.Empty, folderPath).GetSafeFileName()
                    : string.Empty,
                SheetNumber = sheetNumber,
                Orientation = GetOrientation(widthInMm, heightInMm),
                HeightInMm = heightInMm,
                WidthInMm = widthInMm,
                SheetName = sheetName,
            }, keys.KeyFor(viewSheet, folderPath)));
        }

        return [.. SheetBrowserSorter.Sort(collected, item => item.Key, keys.Descending).Select(item => item.Model)];
    }

    private static string NormalizeSheetName(string rawName) => rawName.GetSafeFileName().NormalizeLength();

    /// <summary>Печатаемые листы, видимые в текущей Browser Organization (не placeholder).</summary>
    public static IEnumerable<ViewSheet> GetBrowserVisibleSheets(Document doc, BrowserOrganization organization)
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


    private static IReadOnlyList<string>? GetOrganizationFolderPath(BrowserOrganization organization, ViewSheet viewSheet)
    {
        List<string> folderPath = [];

        try
        {
            foreach (FolderItemInfo? folderInfo in organization.GetFolderItems(viewSheet.Id))
            {
                if (folderInfo?.IsValidObject != true)
                {
                    continue;
                }

                string folderName = folderInfo.Name;
                if (string.IsNullOrWhiteSpace(folderName))
                {
                    continue;
                }

                folderName = folderName.Trim();

                if (SheetBrowserSorter.RejectsExport(folderName))
                {
                    // WHY: имя папки — буквы, цифры, пробелы, точка и запятая; иначе лист не экспортируется.
                    return null;
                }

                folderPath.Add(folderName);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // WHY: GetFolderItems бросает на части листов (часто R2019) — оставляем уже накопленный путь.
        }

        return folderPath;
    }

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

        return hasDigit && decimal.TryParse(normalized.ToString(), SheetNumberStyles, CultureInfo.InvariantCulture, out decimal number) && number <= MaxValidSheetNumber;
    }


}
