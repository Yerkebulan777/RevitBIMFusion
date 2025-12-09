using Microsoft.Extensions.Logging;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Models;
using PdfTableExtractor.Services.Validation;
using System.Diagnostics;
using System.Text;
using Tabula;
using Tabula.Extractors;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using TabulaCell = Tabula.Cell;
using TabulaPageArea = Tabula.PageArea;
using TabulaTable = Tabula.Table;

namespace PdfTableExtractor.Services.Conversion;

/// <summary>
/// Извлекает таблицы из PDF-файлов с помощью Tabula.
/// </summary>
public sealed class TabulaPdfTableExtractor : IPdfTableExtractor
{
    private readonly ExtractionOptions _config;
    private readonly TableValidator _tableValidator;
    private readonly ILogger<TabulaPdfTableExtractor> _logger;
    private readonly Dictionary<string, int> _rejectionReasons = [];

    private int _rejectedTables;

    public TabulaPdfTableExtractor(ExtractionOptions config, ILogger<TabulaPdfTableExtractor> logger)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _tableValidator = new TableValidator(config.TableFilter);
    }

    public IReadOnlyList<TableRegion> Extract(string pdfPath, IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(pdfPath))
        {
            throw new ArgumentException("PDF path was not provided.", nameof(pdfPath));
        }

        _rejectedTables = 0;
        _rejectionReasons.Clear();

        Stopwatch extractTimer = Stopwatch.StartNew();
        List<TableRegion> extractedTables = [];
        StringBuilder pageLog = new();

        try
        {
            using PdfDocument document = PdfDocument.Open(pdfPath, new ParsingOptions() { ClipPaths = true });

            int totalPages = document.NumberOfPages;
            int startPage = Math.Min(totalPages, Math.Max(1, _config.SkipFirstPages));
            int processed = 0;

            _logger.LogInformation("Processing {PageCount} pages (skip first {Skip}).", totalPages, _config.SkipFirstPages);

            for (int pageNumber = startPage; pageNumber <= totalPages; pageNumber++)
            {
                if (_config.DebugPageLimit > 0 && processed >= _config.DebugPageLimit)
                {
                    _logger.LogInformation("Debug page limit reached ({Limit}).", _config.DebugPageLimit);
                    break;
                }

                progress?.Report($"Processing PDF page {pageNumber}/{totalPages}");
                processed++;

                Page page = document.GetPage(pageNumber);
                List<TableRegion> pageTables = ExtractPageTables(page, pageLog);

                if (pageTables.Count > 0)
                {
                    extractedTables.AddRange(pageTables);
                    _ = pageLog.AppendLine($"p{pageNumber}: {pageTables.Count} tables.");
                }
                else
                {
                    _ = pageLog.AppendLine($"p{pageNumber}: 0 tables.");
                }
            }
        }
        finally
        {
            extractTimer.Stop();

            if (pageLog.Length > 0)
            {
                _logger.LogDebug(pageLog.ToString());
            }

            _logger.LogInformation("Extraction finished. Tables: {Count}. Duration: {Duration} ms.", extractedTables.Count, extractTimer.ElapsedMilliseconds);
            LogRejectionSummary();
        }

        return extractedTables;
    }

    private List<TableRegion> ExtractPageTables(Page page, StringBuilder pageLog)
    {
        int pageNum = page.Number;

        try
        {
            TabulaPageArea? pageArea = ObjectExtractor.ExtractPage(page);
            if (pageArea is null)
            {
                return [];
            }

            (bool success, IReadOnlyList<TabulaTable> tables) = TryExtractWithAlgorithm(pageArea, new SpreadsheetExtractionAlgorithm(), pageNum);

            if (!success || tables.Count == 0)
            {
                (success, tables) = TryExtractWithAlgorithm(pageArea, new BasicExtractionAlgorithm(), pageNum);
            }

            if (!success || tables.Count == 0)
            {
                return [];
            }

            List<TableRegion> regions = new(tables.Count);

            foreach (TabulaTable tabulaTable in tables)
            {
                TableRegion? region = ConvertSingleTable(tabulaTable, pageNum);

                if (region is not null)
                {
                    regions.Add(region);
                }
            }

            return regions;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to extract tables from page {Page}", pageNum);
            _ = pageLog.AppendLine($"p{pageNum}: extraction error: {ex.Message}");
            return [];
        }
    }

    private (bool Success, IReadOnlyList<TabulaTable> Tables) TryExtractWithAlgorithm(TabulaPageArea pageArea, IExtractionAlgorithm algorithm, int pageNumber)
    {
        try
        {
            IReadOnlyList<TabulaTable> tables = algorithm.Extract(pageArea);

            if (tables.Count == 0)
            {
                return (false, Array.Empty<TabulaTable>());
            }

            return (true, tables);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Extraction algorithm {Algorithm} failed for page {Page}.", algorithm.GetType().Name, pageNumber);
            return (false, Array.Empty<TabulaTable>());
        }
    }

    private TableRegion? ConvertSingleTable(TabulaTable table, int pageNumber)
    {
        if (table.Rows.Count < _config.MinTableRows || table.ColumnCount < _config.MinTableCols)
        {
            TrackRejection("TooSmall");
            return null;
        }

        if (!IsGeometricallyCoherent(table))
        {
            TrackRejection("Geometry");
            return null;
        }

        List<TableRow> rows = ConvertTableRows(table.Rows);

        if (rows.Count < _config.MinTableRows)
        {
            TrackRejection("EmptyRows");
            return null;
        }

        TableRegion region = new(pageNumber, rows)
        {
            Title = $"Page_{pageNumber}"
        };

        if (!_tableValidator.IsTable(region.Rows))
        {
            TrackRejection("Validator");
            return null;
        }

        return region;
    }

    private static List<TableRow> ConvertTableRows(IReadOnlyList<IReadOnlyList<TabulaCell>> tabulaRows)
    {
        List<TableRow> rows = new(tabulaRows.Count);

        foreach (IReadOnlyList<TabulaCell> tabulaRow in tabulaRows)
        {
            if (tabulaRow.Count == 0)
            {
                continue;
            }

            List<string> cellValues = tabulaRow.Select(cell => cell?.GetText()?.Trim() ?? string.Empty).ToList();
            double verticalPosition = tabulaRow.Average(cell =>
                cell?.BoundingBox is null
                    ? 0.0
                    : (cell.BoundingBox.Top + cell.BoundingBox.Bottom) / 2.0);

            TableRow row = new(verticalPosition, cellValues);
            rows.Add(row);
        }

        return rows;
    }

    private void TrackRejection(string reason)
    {
        _rejectedTables++;
        _ = _rejectionReasons.TryGetValue(reason, out int count);
        _rejectionReasons[reason] = count + 1;
    }

    private void LogRejectionSummary()
    {
        if (_rejectedTables == 0)
        {
            return;
        }

        StringBuilder sb = new();
        _ = sb.AppendLine($"Rejected tables: {_rejectedTables}");

        foreach (KeyValuePair<string, int> kvp in _rejectionReasons)
        {
            string reason = kvp.Key;
            int count = kvp.Value;
            _ = sb.AppendLine($" - {reason}: {count}");
        }

        _logger.LogInformation(sb.ToString());
    }

    private bool IsGeometricallyCoherent(TabulaTable table)
    {
        return table.Rows.Count < 2 || (IsVerticallyCoherent(table) && IsHorizontallyCoherent(table));
    }

    private static bool IsVerticallyCoherent(TabulaTable table)
    {
        const double RowGapStdDevThreshold = 0.4;

        List<double> rowYCenters = table.Rows
            .Where(row => row is not null && row.Count > 0)
            .Select(row => row.Average(c => (c.BoundingBox.Top + c.BoundingBox.Bottom) / 2.0))
            .ToList();

        if (rowYCenters.Count < 2)
        {
            return true;
        }

        List<double> rowGaps = [];

        for (int i = 1; i < rowYCenters.Count; i++)
        {
            rowGaps.Add(rowYCenters[i] - rowYCenters[i - 1]);
        }

        if (rowGaps.Count < 2)
        {
            return true;
        }

        double avgGap = rowGaps.Average();

        if (avgGap <= 0)
        {
            return false;
        }

        double stdDevGaps = Math.Sqrt(rowGaps.Average(v => Math.Pow(v - avgGap, 2)));

        return (stdDevGaps / avgGap) <= RowGapStdDevThreshold;
    }

    private static bool IsHorizontallyCoherent(TabulaTable table)
    {
        const double ColumnCenterStdDevThreshold = 0.05;

        int colCount = table.Rows.Max(r => r?.Count ?? 0);

        if (colCount <= 1)
        {
            return true;
        }

        for (int colIdx = 0; colIdx < colCount; colIdx++)
        {
            List<double> colXCenters = table.Rows
                .Where(row => row is not null && colIdx < row.Count && row[colIdx]?.Width > 0)
                .Select(row => row[colIdx]!.BoundingBox.Left + (row[colIdx]!.BoundingBox.Width / 2.0))
                .ToList();

            if (colXCenters.Count > 1)
            {
                double avgX = colXCenters.Average();
                double stdDevX = Math.Sqrt(colXCenters.Average(v => Math.Pow(v - avgX, 2)));

                if (stdDevX > table.BoundingBox.Width * ColumnCenterStdDevThreshold)
                {
                    return false;
                }
            }
        }

        return true;
    }
}
