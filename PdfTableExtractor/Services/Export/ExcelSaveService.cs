using ClosedXML.Excel;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using PdfTableExtractor.Models;
using System.Diagnostics;

namespace PdfTableExtractor.Services.Export
{
    public sealed class ExcelSaveService
    {
        private readonly ILogger<ExcelSaveService> _logger;
        private readonly ExtractionOptions _config;

        public ExcelSaveService(ILogger<ExcelSaveService> logger, ExtractionOptions config)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _config = config ?? throw new ArgumentNullException(nameof(config));
        }

        /// <summary>
        /// Сохраняет список таблиц в XLSX файл с поддержкой отмены.
        /// </summary>
        public void SaveTablesToExcel(List<TableRegion> tables, string excelPath)
        {
            List<TableRegion> validTables = tables.Where(t => t.Rows?.Count > 0).ToList();

            if (validTables.Count > 0)
            {
                int totalCells = 0;
                PathHelper.DeleteExistsFile(excelPath);
                Stopwatch totalTimer = Stopwatch.StartNew();

                try
                {
                    using XLWorkbook workbook = new();
                    workbook.Properties.Title = "PDF Table Export";
                    workbook.Properties.Author = "PdfTableExtractor";
                    workbook.Properties.Created = DateTime.Now;

                    HashSet<string> usedNames = new(System.StringComparer.OrdinalIgnoreCase);

                    _logger.LogInformation("рџ’ѕ Saving {Count} tables to Excel", validTables.Count);

                    for (int tableIndex = 0; tableIndex < validTables.Count; tableIndex++)
                    {
                        TableRegion table = validTables[tableIndex];

                        try
                        {
                            string sheetName = CreateSafeSheetName(table.Title, tableIndex + 1, usedNames);

                            IXLWorksheet worksheet = workbook.Worksheets.Add(sheetName);

                            int cellCount = WriteTableData(worksheet, table, sheetName);

                            _logger.LogDebug("вњ… Sheet '{SheetName}': {CellCount} cells, {RowCount} rows", sheetName, cellCount, table.Rows.Count);

                            totalCells += cellCount;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning("вљ пёЏ Error creating sheet: {Message}", ex.Message);
                        }
                    }

                    workbook.SaveAs(excelPath);

                    totalTimer.Stop();

                    _logger.LogInformation("вњ… Successfully saved | Time: {SaveTimeMs} ms | Cells: {TotalCells}", totalTimer.ElapsedMilliseconds, totalCells);

                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "вќЊ Failed to save Excel file: {Message}", ex.Message);
                }


            }
        }

        /// <summary>
        /// Быстрая запись данных таблицы в worksheet с пропуском пустых строк/ячеек.
        /// </summary>
        private int WriteTableData(IXLWorksheet worksheet, TableRegion table, string sheetName)
        {
            int cellCount = 0;
            int maxColCount = 0;

            for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
            {
                TableRow row = table.Rows[rowIndex];

                if (row.Cells != null && row.Cells.Count > 0)
                {
                    maxColCount = Math.Max(maxColCount, row.Cells.Count);

                    int excelRow = rowIndex + 1;

                    if (excelRow < 10_000)
                    {
                        for (int colIndex = 0; colIndex < row.Cells.Count; colIndex++)
                        {
                            string? value = row.Cells[colIndex];

                            worksheet.Cell(excelRow, colIndex + 1).Value = value;

                            cellCount++;
                        }
                    }
                }
            }

            bool needAutoFit = table.Rows.Count > 0 && maxColCount > 0 && table.Rows.Count < _config.MaxAutoFitRows;

            if (needAutoFit)
            {
                try
                {
                    int lastRow = Math.Min(table.Rows.Count, _config.MaxAutoFitRows);

                    for (int c = 1; c <= maxColCount; c++)
                    {
                        IXLColumn col = worksheet.Column(c);
                        try
                        {
                            _ = col.AdjustToContents(1, lastRow);
                            if (col.Width > _config.MaxExcelColumnWidth)
                            {
                                col.Width = _config.MaxExcelColumnWidth;
                            }
                            else if (col.Width < _config.MinExcelColumnWidth)
                            {
                                col.Width = _config.MinExcelColumnWidth;
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug("вљ пёЏ AutoFit column {Column} failed: {Message}", c, ex.Message);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("вљ пёЏ AutoFit error: {Message}", ex.Message);
                }
            }
            else if (table.Rows.Count > _config.MaxAutoFitRows)
            {
                _logger.LogDebug("вљ пёЏ AutoFit skipped for '{SheetName}': too many rows ({RowCount})", sheetName, table.Rows.Count);
            }

            return cellCount;
        }

        /// <summary>
        /// Создает безопасное имя листа Excel.
        /// </summary>
        private string CreateSafeSheetName(string originalTitle, int tableNumber, HashSet<string> usedNames)
        {
            string baseName = StringHelper.ReplaceInvalidChars(originalTitle);

            if (string.IsNullOrWhiteSpace(baseName))
            {
                baseName = $"Table_{tableNumber}";
            }

            if (usedNames.Contains(baseName))
            {
                string originalBaseName = baseName;
                int suffix = 2;
                do
                {
                    string suffixStr = $"_{suffix}";
                    int available = 31 - suffixStr.Length;
                    baseName = originalBaseName.Length > available
                        ? originalBaseName.Substring(0, available) + suffixStr
                        : originalBaseName + suffixStr;
                    suffix++;
                }
                while (usedNames.Contains(baseName));
            }

            _ = usedNames.Add(baseName);

            return baseName;
        }



    }
}
