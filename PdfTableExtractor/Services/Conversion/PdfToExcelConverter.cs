using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Models;
using PdfTableExtractor.Services.Export;
using System.Diagnostics;
using System.IO;

namespace PdfTableExtractor.Services.Conversion;

/// <summary>
/// Координирует преобразование PDF в Excel: проверку, извлечение и экспорт.
/// </summary>
public sealed class PdfToExcelConverter : IPdfConversionService
{
    private readonly ExtractionOptions _config;
    private readonly ILogger<PdfToExcelConverter> _logger;
    private readonly ExcelSaveService _excelSaver;
    private readonly IPdfTableExtractor _tableExtractor;

    public PdfToExcelConverter(
        ExtractionOptions options,
        ILogger<PdfToExcelConverter> logger,
        ExcelSaveService? excelSaver = null,
        IPdfTableExtractor? tableExtractor = null)
    {
        _config = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _excelSaver = excelSaver ?? new ExcelSaveService(_logger, _config);
        _tableExtractor = tableExtractor ?? new TabulaPdfTableExtractor(_config, _logger);
    }

    public ConversionResult Convert(string pdfPath, IProgress<string>? progress = null)
    {
        using IDisposable scope = _logger.BeginScope("PdfConversion");

        _logger.LogInformation("Starting PDF в†’ Excel conversion for {File}", Path.GetFileName(pdfPath));

        if (!ValidateInputFile(pdfPath))
        {
            _logger.LogWarning("Input PDF file is not valid: {File}", pdfPath);
            return new ConversionResult(false, string.Empty, 0, "Input PDF file failed validation.");
        }

        Stopwatch timer = Stopwatch.StartNew();
        string excelPath = GenerateSafeExcelPath(pdfPath);

        try
        {
            progress?.Report("Extracting tables from PDF...");
            IReadOnlyList<TableRegion> tables = _tableExtractor.Extract(pdfPath, progress);

            if (tables.Count == 0)
            {
                _logger.LogWarning("No tables were found in {File}", pdfPath);
                return new ConversionResult(false, string.Empty, 0, "No tables were found in the provided PDF.");
            }

            _excelSaver.SaveTablesToExcel(tables.ToList(), excelPath);
            _logger.LogInformation("Saved {Count} tables to Excel in {Elapsed} ms.", tables.Count, timer.ElapsedMilliseconds);

            return new ConversionResult(true, excelPath, tables.Count);
        }
        catch (Exception ex)
        {
            PathHelper.DeleteExistsFile(excelPath);
            InvalidOperationException conversionEx = CreateConversionException(ex);
            return new ConversionResult(false, string.Empty, 0, conversionEx.Message);
        }
        finally
        {
            timer.Stop();
            _logger.LogDebug("PDF conversion finished in {Elapsed} ms.", timer.ElapsedMilliseconds);
        }
    }

    /// <summary>
    /// Точка входа для обеспечения обратной совместимости.
    /// </summary>
    public ConversionResult ProcessPdfForRevit(string pdfPath, IProgress<string>? progress = null)
    {
        return Convert(pdfPath, progress);
    }

    private InvalidOperationException CreateConversionException(Exception ex)
    {
        if (ex is InvalidOperationException already)
        {
            return already;
        }

        _logger.LogError(ex, "Unhandled exception during PDF conversion.");

        return ex switch
        {
            FileNotFoundException => new InvalidOperationException("PDF file was not found.", ex),
            IOException => new InvalidOperationException("Failed to read PDF file.", ex),
            _ => new InvalidOperationException("Failed to convert PDF file. See logs for details.", ex),
        };
    }

    private bool ValidateInputFile(string pdfPath)
    {
        if (string.IsNullOrWhiteSpace(pdfPath))
        {
            return false;
        }

        FileInfo fileInfo = new(pdfPath);

        if (!fileInfo.Exists)
        {
            _logger.LogWarning("PDF file does not exist: {File}", pdfPath);
            return false;
        }

        if (!string.Equals(fileInfo.Extension, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("File is not a PDF: {File}", pdfPath);
            return false;
        }

        long maxBytes = _config.MaxFileSizeMB * 1024L * 1024L;

        if (fileInfo.Length > maxBytes)
        {
            _logger.LogWarning("PDF file exceeds configured size limit: {SizeBytes} bytes.", fileInfo.Length);
            return false;
        }

        return true;
    }

    private static string GenerateSafeExcelPath(string pdfPath)
    {
        string directory = Path.GetDirectoryName(pdfPath) ?? Environment.CurrentDirectory;
        string fileName = Path.GetFileNameWithoutExtension(pdfPath);
        string candidate = Path.Combine(directory, $"{fileName}_tables.xlsx");

        int counter = 1;

        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{fileName}_tables_{counter}.xlsx");
            counter++;
        }

        // Проверяем, что сгенерированный путь остаётся в пределах ожидаемой директории.
        string fullPath = Path.GetFullPath(candidate);
        return !fullPath.StartsWith(Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase)
            ? throw new InvalidOperationException("Potential path traversal vulnerability detected.")
            : candidate;
    }
}
