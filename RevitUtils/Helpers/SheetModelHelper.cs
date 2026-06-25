using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Models;

namespace RevitUtils.Helpers;

public static class SheetModelHelper
{
    /// <summary>Получает модели листов для последующей печати.</summary>
    public static IEnumerable<SheetModel> GetSheetModels(Document doc, ILogger logger)
    {
        var organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);

        Dictionary<ElementId, FamilyInstance> titleBlocksBySheetId = GetTitleBlocksBySheetId(doc);

        IEnumerable<ViewSheet> validSheets = GetBrowserVisibleSheets(doc, organization);

        foreach (ViewSheet viewSheet in validSheets)
        {
            string sheetName = viewSheet.Name;
            string sheetNumber = viewSheet.SheetNumber;

            if (titleBlocksBySheetId.TryGetValue(viewSheet.Id, out FamilyInstance titleBlock))
            {
                double widthInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_WIDTH).AsDouble());
                double heightInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_HEIGHT).AsDouble());

                IReadOnlyList<string> folderPath = GetOrganizationFolderPath(organization, viewSheet);

                string groupName = GetOrganizationGroupName(folderPath);

                if (IsValidSheetName(groupName, sheetName, sheetNumber))
                {
                    SheetBrowserSortKey sortkey = GetBrowserSortKey(organization, viewSheet, folderPath, logger);

                    PageOrientationType orientation = GetOrientation(widthInMm, heightInMm);

                    yield return new SheetModel(viewSheet.Id)
                    {
                        BrowserSortKey = sortkey,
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

    private static SheetBrowserSortKey GetBrowserSortKey(BrowserOrganization organization, ViewSheet viewSheet, IReadOnlyList<string> folderPath, ILogger logger)
    {
        Parameter? sortingParameter = GetSortingParameter(organization, logger);

        if (sortingParameter != null && sortingParameter.Id != ElementId.InvalidElementId)
        {
            return sortingParameter.StorageType switch
            {
                StorageType.Double => SheetBrowserSortKey.FromNumber(folderPath, sortingParameter.AsDouble()),
                StorageType.Integer => SheetBrowserSortKey.FromNumber(folderPath, sortingParameter.AsInteger()),
                StorageType.String => SheetBrowserSortKey.FromText(folderPath, sortingParameter.AsString()),
                StorageType.ElementId => SheetBrowserSortKey.FromText(folderPath, sortingParameter.AsElement()?.Name ?? string.Empty),
                _ => SheetBrowserSortKey.FromText(folderPath, sortingParameter.AsValueString()),
            };
        }

        return SheetBrowserSortKey.FromText(folderPath, viewSheet.SheetNumber);
    }

    private static Parameter? GetSortingParameter(BrowserOrganization organization, ILogger logger)
    {
#if REVIT2026
        // WHY: version-stability — SortingParameterId устарел в Revit 2026, replacement через GetSortingParameterIdPath
        IList<ElementId> path = organization.GetSortingParameterIdPath();
        // Последний ElementId — это leaf-параметр, чьё значение управляет сортировкой;
        // предыдущие id в path — только hops по ссылкам, не сами параметры сортировки.
        ElementId sortingParameterId = path is { Count: > 0 } ? path[^1] : ElementId.InvalidElementId;
#else
#pragma warning disable CS0618
        ElementId sortingParameterId = organization.SortingParameterId;
#pragma warning restore CS0618
#endif

        logger.LogDebug("Sorting parameter ID: {SortingParameterId}", sortingParameterId);

        if (sortingParameterId != ElementId.InvalidElementId)
        {
            foreach (Parameter parameter in organization.GetOrderedParameters())
            {
                if (parameter.Id == sortingParameterId)
                {
                    return parameter;
                }
            }
        }

        return null;
    }

    private static bool IsValidSheetName(string groupName, string sheetName, string sheetNumber) => !string.IsNullOrWhiteSpace(sheetName) && !string.IsNullOrWhiteSpace(sheetNumber) && !groupName.Contains("#") && !sheetName.Contains("#");

    public static bool HasSheets(Document doc) => doc.CollectElements().OfClass<ViewSheet>().Any();



}
