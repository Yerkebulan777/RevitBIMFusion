using System.IO;

namespace FamilyAutoValidator.Core;

/// <summary>Строки листов Excel-отчёта (порт ExportLastReport) плюс лист «Сводка» и листы пакетного отчёта.</summary>
public static class FmReportSheetsBuilder
{
    private const string FamilySheetName = "Семейства и системные типоразме"; // как у кнопки «Скачать отчет» плагина (лимит Excel 31 символ)
    private const string IgnoredSheetName = "Игнорируемые семейства и систем";

    public static List<XlsxSheet> BuildModelReport(FmModelReport report)
    {
        List<IReadOnlyList<XlsxCell>> familyRows = [];
        List<IReadOnlyList<XlsxCell>> typeSizeRows = [];
        List<IReadOnlyList<XlsxCell>> ignoredFamilyRows = [];
        List<IReadOnlyList<XlsxCell>> ignoredTypeSizeRows = [];

        foreach (FmFamilyEntry family in report.Families)
        {
            List<IReadOnlyList<XlsxCell>> familySheetRows = family.IsTypeSize ? typeSizeRows : familyRows;
            List<IReadOnlyList<XlsxCell>> ignoredSheetRows = family.IsTypeSize ? ignoredTypeSizeRows : ignoredFamilyRows;

            foreach (FmTypeSize? type in EnumerateTypes(family))
            {
                IReadOnlyList<(int Code, int? MustUpdateStatus)> statuses = FmEntryStatus.GetStatuses(family, type);
                string status = FmEntryStatus.GetTypeStatus(family, type);
                bool ignored = FmEntryStatus.IsIgnored(statuses);
                int count = type?.InstanceCount ?? family.CountOfElement;
                int style = statuses.Any(item => FmValidationStatusText.IsError(item.Code, item.MustUpdateStatus)) ? 2 : 3;
                List<XlsxCell> row = family.IsTypeSize
                    ? BuildTypeSizeRow(family, type, status, count, style)
                    : BuildFamilyRow(family, type, status, count, style);
                (ignored ? ignoredSheetRows : familySheetRows).Add(row);
            }
        }

        FmValidationSummary summary = report.Summary;
        List<IReadOnlyList<XlsxCell>> sheet1 =
        [
            Header("Название проекта revit", "Название проекта", "Шифр", "Версия", "Автор", "ПЧ"),
            [new XlsxCell(report.ModelTitle), new XlsxCell(report.Project?.ProjectName), new XlsxCell(report.Project?.Code), new XlsxCell(null), new XlsxCell(Environment.UserName), new XlsxCell(report.PackageNumber)],
            [],
            Header("Дата и время создания", "Количество семейств", "Количество ошибок", "Количество системных типоразмеров", "Количество ошибок в системных типоразмерах", "Процент валидации %"),
            [new XlsxCell(report.CheckTime.ToString("dd-MM-yyyy HH:mm")), new XlsxCell(summary.FamilyCount), new XlsxCell(summary.FamilyErrorCount), new XlsxCell(summary.TypeSizeCount), new XlsxCell(summary.TypeSizeErrorCount), new XlsxCell(summary.Percent)],
            [],
            Header("Категория revit", "Семейства", "Тип-размер", "Статус", "Валидация класса жилья и города", "Количество элементов", "Ссылка на семейство", "Примечание", "Ссылка на стандарт", "Комментарий проектировщика", "Решение"),
        ];
        sheet1.AddRange(familyRows);
        sheet1.Add([]);
        sheet1.Add(Header("Категория revit", "Тип-размер", "Статус", "Валидация класса жилья и города", "Ссылка на типоразмер", "Количество элементов", "Примечание", "Ссылка на стандарт", "Комментарий проектировщика", "Решение"));
        sheet1.AddRange(typeSizeRows);

        var ignoredSheet = new List<IReadOnlyList<XlsxCell>>
        {
            Header("Категория revit", "Семейства", "Тип-размер", "Статус", "Ссылка на семейство"),
        };
        ignoredSheet.AddRange(ignoredFamilyRows.Select(row => new[] { row[0], row[1], row[2], row[3], row[6] }));
        ignoredSheet.Add([]);
        ignoredSheet.Add(Header("Категория revit", "Тип-размер", "Статус", "Ссылка на типоразмер"));
        ignoredSheet.AddRange(ignoredTypeSizeRows.Select(row => new[] { row[0], row[1], row[2], row[4] }));

        return
        [
            new XlsxSheet(FamilySheetName, sheet1, 45),
            new XlsxSheet(IgnoredSheetName, ignoredSheet, 60),
            new XlsxSheet("Сводка", BuildSummaryRows(report.ModelTitle, report.Project, report.PackageNumber, report.CheckTime, summary), 45),
        ];
    }

    /// <summary>Листы пакетного отчёта: строка на модель и суммы причин по всем моделям.</summary>
    public static List<XlsxSheet> BuildBatchReport(IReadOnlyList<FmModelValidationResult> models)
    {
        var sheet = new List<IReadOnlyList<XlsxCell>>
        {
            Header("Модель", "Шифр", "Процент валидации %", "Семейств", "Ошибок семейств", "Системных типов", "Ошибок системных типов", "Статус"),
        };
        var causes = new Dictionary<string, (int Families, int TypeSizes)>(StringComparer.OrdinalIgnoreCase);
        foreach (FmModelValidationResult model in models)
        {
            string status = model.Success ? "Готово" : model.Error ?? "Ошибка";
            FmValidationSummary? summary = model.Summary;
            sheet.Add(
            [
                new XlsxCell(Path.GetFileName(model.FileName)),
                new XlsxCell(model.Code),
                new XlsxCell(summary?.Percent),
                new XlsxCell(summary?.FamilyCount),
                new XlsxCell(summary?.FamilyErrorCount),
                new XlsxCell(summary?.TypeSizeCount),
                new XlsxCell(summary?.TypeSizeErrorCount),
                new XlsxCell(status, model.Success ? 3 : 2),
            ]);
            if (summary is null)
            {
                continue;
            }

            foreach (FmCauseCount cause in summary.Causes)
            {
                (int Families, int TypeSizes) count = causes.TryGetValue(cause.Reason, out var existing) ? existing : (0, 0);
                causes[cause.Reason] = (count.Families + cause.FamilyCount, count.TypeSizes + cause.TypeSizeCount);
            }
        }

        var causesSheet = new List<IReadOnlyList<XlsxCell>>
        {
            Header("Причина", "Семейств", "Типоразмеров"),
        };
        causesSheet.AddRange(causes
            .Select(pair => new[] { new XlsxCell(pair.Key), new XlsxCell(pair.Value.Families), new XlsxCell(pair.Value.TypeSizes) })
            .OrderByDescending(row => (row[1].Value as int? ?? 0) + (row[2].Value as int? ?? 0)));

        return
        [
            new XlsxSheet("Модели", sheet, 45),
            new XlsxSheet("Причины", causesSheet, 60),
        ];
    }

    private static List<IReadOnlyList<XlsxCell>> BuildSummaryRows(string modelTitle, FmProject? project, int packageNumber, DateTime checkTime, FmValidationSummary summary)
    {
        List<IReadOnlyList<XlsxCell>> rows =
        [
            Header("Параметр", "Значение"),
            [new XlsxCell("Модель"), new XlsxCell(modelTitle)],
            [new XlsxCell("Проект BI Design"), new XlsxCell(project?.ProjectName)],
            [new XlsxCell("Шифр"), new XlsxCell(project?.Code)],
            [new XlsxCell("ПЧ"), new XlsxCell(packageNumber)],
            [new XlsxCell("Дата и время проверки"), new XlsxCell(checkTime.ToString("dd-MM-yyyy HH:mm"))],
            [],
            [new XlsxCell("Процент валидации, %", 1), new XlsxCell(summary.Percent, summary.Percent >= 90 ? 3 : 2)],
            [new XlsxCell("Семейств всего", 1), new XlsxCell(summary.FamilyCount)],
            [new XlsxCell("Семейств с ошибками", 1), new XlsxCell(summary.FamilyErrorCount, summary.FamilyErrorCount > 0 ? 2 : 3)],
            [new XlsxCell("Системных типов всего", 1), new XlsxCell(summary.TypeSizeCount)],
            [new XlsxCell("Системных типов с ошибками", 1), new XlsxCell(summary.TypeSizeErrorCount, summary.TypeSizeErrorCount > 0 ? 2 : 3)],
            [],
            Header("Причина", "Семейств", "Типоразмеров"),
        ];
        rows.AddRange(summary.Causes.Select(cause => new[] { new XlsxCell(cause.Reason), new XlsxCell(cause.FamilyCount), new XlsxCell(cause.TypeSizeCount) }));
        return rows;
    }

    /// <summary>Семейство без типоразмеров идёт в отчёт одной строкой (порт ExportLastReport: тип null).</summary>
    private static IEnumerable<FmTypeSize?> EnumerateTypes(FmFamilyEntry family)
    {
        return family.Types.Count > 0 ? family.Types : new FmTypeSize?[] { null };
    }

    private static List<XlsxCell> BuildFamilyRow(FmFamilyEntry family, FmTypeSize? type, string status, int count, int style)
    {
        return
        [
            new XlsxCell(family.RevitCategoryName),
            new XlsxCell(family.FamilyName),
            new XlsxCell(type?.Name ?? family.FamilyName),
            new XlsxCell(status, style),
            new XlsxCell(type?.StatusOfClassAndCity),
            new XlsxCell(count),
            new XlsxCell(family.Url),
            new XlsxCell(family.Remark),
            new XlsxCell(family.WikiUrl),
            new XlsxCell(type?.CommentDesigner),
            new XlsxCell(null),
        ];
    }

    private static List<XlsxCell> BuildTypeSizeRow(FmFamilyEntry family, FmTypeSize? type, string status, int count, int style)
    {
        return
        [
            new XlsxCell(family.RevitCategoryName),
            new XlsxCell(type?.Name ?? family.FamilyName),
            new XlsxCell(status, style),
            new XlsxCell(type?.StatusOfClassAndCity),
            new XlsxCell(family.Url),
            new XlsxCell(count),
            new XlsxCell(family.Remark),
            new XlsxCell(family.WikiUrl),
            new XlsxCell(type?.CommentDesigner),
            new XlsxCell(null),
        ];
    }

    private static List<XlsxCell> Header(params string[] titles)
    {
        return [.. titles.Select(title => new XlsxCell(title, 1))];
    }
}
