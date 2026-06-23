using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Models;
using System.Text;

namespace RevitUtils.Helpers;

public static class SheetModelHelper
{
    /// <summary>Получает модели листов для последующей печати.</summary>
    public static IEnumerable<SheetModel> GetSheetModels(Document doc, ILogger logger)
    {
        var organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);

        Dictionary<ElementId, FamilyInstance> titleBlocksBySheetId = GetTitleBlocksBySheetId(doc);

        IEnumerable<ViewSheet> validSeets = GetBrowserVisibleSheets(doc, organization);

        bool isDescending = IsDescending(organization);

        foreach (ViewSheet viewSheet in validSeets)
        {
            string sheetName = viewSheet.Name;
            string sheetNumber = viewSheet.SheetNumber;

            if (titleBlocksBySheetId.TryGetValue(viewSheet.Id, out FamilyInstance? titleBlock))
            {
                double widthInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_WIDTH).AsDouble());
                double heightInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_HEIGHT).AsDouble());

                IReadOnlyList<string> folderPath = GetOrganizationFolderPath(organization, viewSheet);

                string groupName = GetOrganizationGroupName(folderPath);

                if (IsValidSheetName(groupName, sheetName, sheetNumber))
                {
                    SheetBrowserSortKey sortkey = GetBrowserSortKey(organization, viewSheet, folderPath);

                    PageOrientationType orientation = GetOrientation(widthInMm, heightInMm);

                    yield return new SheetModel(viewSheet.Id)
                    {
                        BrowserSortKey = sortkey,
                        SheetNumber = sheetNumber,
                        OrganizationGroupName = groupName,
                        IsBrowserDescending = isDescending,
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
        string normalizedNumber = NormalizeSheetNumber(sheetNumber);

        string sheetTitle = string.IsNullOrWhiteSpace(groupName)
            ? $"{projectName} - Лист-{normalizedNumber} - {viewSheetName}"
            : $"{projectName} - Лист-{groupName}-{normalizedNumber} - {viewSheetName}";

        string sheetName = sheetTitle.NormalizeLength();
        return sheetName.ReplaceInvalidChars();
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


    private static IReadOnlyList<string> GetOrganizationFolderPath(BrowserOrganization? organization, ViewSheet viewSheet)
    {
        if (organization != null)
        {
            IList<FolderItemInfo> folderItems = organization.GetFolderItems(viewSheet.Id);

            if (folderItems.Count > 0)
            {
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
        }

        return [];
    }

    private static string GetOrganizationGroupName(IReadOnlyList<string> folderPath)
    {
        if (folderPath.Count > 0)
        {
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

        return string.Empty;
    }

    private static SheetBrowserSortKey GetBrowserSortKey(BrowserOrganization organization, ViewSheet viewSheet, IReadOnlyList<string> folderPath)
    {
        Parameter sortingParameter = GetParameterById(organization);

        if (sortingParameter.Id != ElementId.InvalidElementId)
        {
            return sortingParameter.StorageType switch
            {
                StorageType.Double => SheetBrowserSortKey.FromNumber(folderPath, sortingParameter.AsDouble()),
                StorageType.Integer => SheetBrowserSortKey.FromNumber(folderPath, sortingParameter.AsInteger()),
                StorageType.String => SheetBrowserSortKey.FromText(folderPath, sortingParameter.AsString()),
                _ => SheetBrowserSortKey.FromText(folderPath, sortingParameter.AsValueString()),
            };
        }

        return SheetBrowserSortKey.FromText(folderPath, viewSheet.SheetNumber);
    }


    private static bool IsDescending(BrowserOrganization organization) => organization.SortingOrder == SortingOrder.Descending;

    private static Parameter GetParameterById(BrowserOrganization organization)
    {
        ElementId sortingParameterId = organization.SortingParameterId;

        var bip = (BuiltInParameter)sortingParameterId.IntegerValue;

        Parameter? orgParameter = organization.FindParameter(bip);

        if (orgParameter is not null)
        {
            return orgParameter;
        }

        foreach (Parameter parameter in organization.GetOrderedParameters())
        {
            if (parameter.Id == sortingParameterId)
            {
                return parameter;
            }
        }

        throw new NotImplementedException("SortingParameterId failed");
    }

    private static bool IsValidSheetName(string groupName, string sheetName, string sheetNumber) => !string.IsNullOrWhiteSpace(sheetName) && !string.IsNullOrWhiteSpace(sheetNumber) && !groupName.Contains("#") && !sheetName.Contains("#");

    public static bool HasSheets(Document doc) => doc.CollectElements().OfClass<ViewSheet>().Any();

    private static string NormalizeSheetNumber(string inputSheetNumber) => inputSheetNumber.ReplaceInvalidChars();


}
