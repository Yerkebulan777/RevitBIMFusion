using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using RevitUtils.Models;
using System.Text;

namespace RevitUtils.Helpers
{
    public static class SheetModelHelper
    {
        /// <summary>
        /// Получает и сортирует модели листов для последующей печати
        /// </summary>
        public static List<SheetModel> GetSortedSheetModels(Document doc, bool colorEnabled, out string output)
        {
            StringBuilder builder = new();
            BrowserOrganization? organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);

            List<SheetModel> sortedSheets = SortSheetModels(
                GetSheetModels(doc, colorEnabled, organization),
                IsDescending(organization));

            string currentGroup = string.Empty;

            foreach (SheetModel sheet in sortedSheets)
            {
                if (currentGroup != sheet.OrganizationGroupName)
                {
                    currentGroup = sheet.OrganizationGroupName;
                    _ = builder.AppendLine($"📁 Group: {currentGroup}");
                }

                _ = builder.AppendLine($" 📄 {sheet.SheetNumber} - {sheet.SheetName} ({sheet.WidthInMm}x{sheet.HeightInMm})");

            }

            output = builder.ToString();

            return sortedSheets;
        }

        /// <summary>
        /// Получает и группирует данные листов для последующей печати
        /// </summary>
        public static IEnumerable<SheetModel> GetSheetModels(Document doc, bool colorEnabled)
        {
            return GetSheetModels(doc, colorEnabled, BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc));
        }

        private static IEnumerable<SheetModel> GetSheetModels(Document doc, bool colorEnabled, BrowserOrganization? organization)
        {
            int fallbackOrder = 0;

            foreach (ViewSheet viewSheet in GetBrowserVisibleSheets(doc, organization))
            {
                FamilyInstance? titleBlock = GetTitleBlock(doc, viewSheet);

                if (titleBlock != null)
                {
                    double widthInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_WIDTH).AsDouble());
                    double heightInMm = UnitManager.FootToMm(titleBlock.get_Parameter(BuiltInParameter.SHEET_HEIGHT).AsDouble());

                    string sheetNumber = viewSheet.SheetNumber;
                    string sheetName = viewSheet.Name;

                    if (viewSheet.CanBePrinted && !viewSheet.IsPlaceholder)
                    {
                        PageOrientationType orientation = GetOrientation(widthInMm, heightInMm);
                        IReadOnlyList<string> folderPath = GetOrganizationFolderPath(organization, viewSheet);
                        string groupName = GetOrganizationGroupName(folderPath);

                        // M0.5: magic filter убран — все листы проходят, кроме явно невалидных (пустое имя, # в имени)
                        if (IsValidSheet(groupName, sheetName))
                        {
                            yield return new SheetModel(viewSheet.Id)
                            {
                                SheetNumber = sheetNumber,
                                OrganizationGroupName = groupName,
                                BrowserSortKey = GetBrowserSortKey(organization, viewSheet, folderPath, fallbackOrder),
                                IsColorEnabled = colorEnabled,
                                Orientation = orientation,
                                HeightInMm = heightInMm,
                                WidthInMm = widthInMm,
                                SheetName = sheetName,
                            };
                        }
                    }
                }

                fallbackOrder++;
            }
        }

        /// <summary>
        /// Сортирует модели листов в порядке браузера Revit
        /// </summary>
        public static List<SheetModel> SortSheetModels(IEnumerable<SheetModel> sheetModels, bool descending = false)
        {
            if (sheetModels == null)
            {
                throw new ArgumentNullException(nameof(sheetModels), "Sheet models collection cannot be null.");
            }

            return SheetBrowserSorter.SortByBrowserOrder(sheetModels, GetEffectiveSortKey, descending);
        }

        /// <summary>
        /// Форматирует имя листа по заданным параметрам
        /// </summary>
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
            IEnumerable<ViewSheet> sheets = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(sheet => sheet.IsValidObject && sheet.CanBePrinted && !sheet.IsPlaceholder);

            if (organization == null)
            {
                return sheets;
            }

            return sheets.Where(sheet => organization.AreFiltersSatisfied(sheet.Id));
        }

        private static FamilyInstance? GetTitleBlock(Document doc, ViewSheet viewSheet)
        {
            return new FilteredElementCollector(doc, viewSheet.Id)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .FirstElement() as FamilyInstance;
        }

        /// <summary>
        /// Определяет ориентацию страницы по ширине и высоте
        /// </summary>
        private static PageOrientationType GetOrientation(double width, double height)
        {
            return width > height ? PageOrientationType.Landscape : PageOrientationType.Portrait;
        }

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

        /// <summary>
        /// Получает имя организационной группы
        /// </summary>
        private static string GetOrganizationGroupName(IReadOnlyList<string> folderPath)
        {
            if (folderPath.Count == 0)
            {
                return string.Empty;
            }

            StringBuilder builder = new(folderPath.Count);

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

            if (parameter == null)
            {
                return SheetBrowserSortKey.FromText(folderPath, viewSheet.SheetNumber, fallbackOrder);
            }

            return parameter.StorageType switch
            {
                StorageType.Double => SheetBrowserSortKey.FromNumber(folderPath, parameter.AsDouble(), fallbackOrder),
                StorageType.Integer => SheetBrowserSortKey.FromNumber(folderPath, parameter.AsInteger(), fallbackOrder),
                StorageType.String => SheetBrowserSortKey.FromText(folderPath, parameter.AsString(), fallbackOrder),
                _ => SheetBrowserSortKey.FromText(folderPath, parameter.AsValueString(), fallbackOrder),
            };
        }

        private static ElementId GetSortingParameterId(BrowserOrganization organization)
        {
#pragma warning disable CS0618
            return organization.SortingParameterId;
#pragma warning restore CS0618
        }

        private static bool IsDescending(BrowserOrganization? organization)
        {
            return organization?.SortingOrder == SortingOrder.Descending;
        }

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

        /// <summary>
        /// Проверяет валидность модели листа
        /// </summary>
        private static bool IsValidSheet(string groupName, string sheetName)
        {
            bool nameCheck = !string.IsNullOrWhiteSpace(sheetName) && sheetName.Length > 5;
            bool symbolCheck = !groupName.Contains("#") && !sheetName.Contains("#");
            // M0.5: Убран магический фильтр digitalSheetNumber is > 0 and < 500
            // Листы с номерами 0, 1-500, 500+ теперь проходят одинаково.
            return symbolCheck && nameCheck;
        }

        private static SheetBrowserSortKey GetEffectiveSortKey(SheetModel sheet)
        {
            if (sheet.BrowserSortKey.IsExplicit)
            {
                return sheet.BrowserSortKey;
            }

            return SheetBrowserSortKey.FromText([sheet.OrganizationGroupName], sheet.SheetNumber, 0);
        }

        /// <summary>
        /// Получает чистый номер листа
        /// </summary>
        private static string NormalizeSheetNumber(string inputSheetNumber)
        {
            return inputSheetNumber.ReplaceInvalidChars().TrimStart('0').TrimEnd('.');
        }


    }
}
