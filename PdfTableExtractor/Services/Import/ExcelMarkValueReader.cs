using ClosedXML.Excel;
using Microsoft.Extensions.Logging;
using PdfTableExtractor.Abstractions;
using System.IO;

namespace PdfTableExtractor.Services.Import;

/// <summary>
/// Считывает пары «марка элемента — значение параметра» из файлов Excel с помощью ClosedXML.
/// </summary>
public sealed class ExcelMarkValueReader : IExcelMarkValueReader
{
    private readonly ILogger<ExcelMarkValueReader> _logger;

    public ExcelMarkValueReader(ILogger<ExcelMarkValueReader> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyDictionary<string, string> ReadMarkValueMap(string excelPath)
    {
        if (string.IsNullOrWhiteSpace(excelPath))
        {
            throw new ArgumentException("Excel path was not provided.", nameof(excelPath));
        }

        if (!File.Exists(excelPath))
        {
            throw new FileNotFoundException("Excel file was not found.", excelPath);
        }

        Dictionary<string, string> markToValue = new(StringComparer.OrdinalIgnoreCase);

        try
        {
            using XLWorkbook workbook = new(excelPath);

            foreach (IXLWorksheet worksheet in workbook.Worksheets)
            {
                foreach (IXLRow row in worksheet.RowsUsed())
                {
                    string mark = row.Cell(1).GetString();
                    string value = row.Cell(2).GetString();

                    if (string.IsNullOrWhiteSpace(mark) || string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    markToValue[mark] = value;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read Excel data from {File}", excelPath);
            throw;
        }

        _logger.LogInformation("Read {Count} mark/value pairs from Excel file {File}", markToValue.Count, excelPath);

        return markToValue;
    }
}
