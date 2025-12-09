using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Models;
using PdfTableExtractor.Services.Import;
using PdfTableExtractor.Services.Revit;
using System.Diagnostics;
using System.IO;

namespace PdfTableExtractor.Handlers;

/// <summary>
/// External event handler responsible for importing data from Excel into Revit.
/// </summary>
public sealed class ApplyExcelDataHandler : IExternalEventHandler
{
    private readonly ILogger<ApplyExcelDataHandler> _logger;
    private readonly IExcelMarkValueReader _excelReader;
    private readonly IRevitParameterUpdater _parameterUpdater;

    private string? _excelPath;
    private Definition? _targetParameter;
    private ApplyDataResult? _lastResult;

    public ApplyExcelDataHandler(
        ILogger<ApplyExcelDataHandler> logger,
        IExcelMarkValueReader? excelReader = null,
        IRevitParameterUpdater? parameterUpdater = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _excelReader = excelReader ?? new ExcelMarkValueReader(_logger);
        _parameterUpdater = parameterUpdater ?? new RevitParameterUpdater(_logger);
    }

    /// <summary>
    /// Stores execution context before external event is raised.
    /// </summary>
    public void Prepare(string excelPath, Definition targetParameter)
    {
        _excelPath = excelPath ?? throw new ArgumentNullException(nameof(excelPath));
        _targetParameter = targetParameter ?? throw new ArgumentNullException(nameof(targetParameter));
        _lastResult = null;
    }

    /// <summary>
    /// Returns the result of the last execution, if available.
    /// </summary>
    public ApplyDataResult? GetLastResult()
    {
        return _lastResult;
    }

    public void Execute(UIApplication app)
    {
        Stopwatch timer = Stopwatch.StartNew();

        try
        {
            if (!ValidateInput())
            {
                return;
            }

            Document document = app.ActiveUIDocument.Document;
            _logger.LogInformation("Starting Excel import for document {Document}", document.Title);

            IReadOnlyDictionary<string, string> markToValue = _excelReader.ReadMarkValueMap(_excelPath!);

            if (markToValue.Count == 0)
            {
                _lastResult = new ApplyDataResult(false, 0, 0, "No records were found in the Excel file.");
                _logger.LogWarning("Excel file {Path} did not contain any mark/value rows.", _excelPath);
                return;
            }

            _logger.LogInformation("Loaded {Count} rows from Excel.", markToValue.Count);

            _lastResult = _parameterUpdater.Apply(document, _targetParameter!, markToValue);

            timer.Stop();
            _logger.LogInformation("Excel import finished. Success: {Success}, Updated: {Updated}/{Total}, Duration: {Elapsed} ms",
                _lastResult.Success, _lastResult.UpdatedCount, _lastResult.TotalCount, timer.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _lastResult = new ApplyDataResult(false, 0, 0, $"Error: {ex.Message}");
            _logger.LogError(ex, "Unhandled error while applying Excel data to Revit.");
            StringHelper.CopyToClipboard(ex.ToString());
        }
    }

    public string GetName()
    {
        return "Apply Excel Data to Revit Elements";
    }

    private bool ValidateInput()
    {
        if (string.IsNullOrWhiteSpace(_excelPath) || _targetParameter is null)
        {
            _lastResult = new ApplyDataResult(false, 0, 0, "Excel path or target parameter is missing.");
            _logger.LogError("ApplyExcelDataHandler.Execute was called without Prepare().");
            return false;
        }

        if (!File.Exists(_excelPath))
        {
            _lastResult = new ApplyDataResult(false, 0, 0, $"Excel file not found: {_excelPath}");
            _logger.LogError("Excel file not found: {Path}", _excelPath);
            return false;
        }

        return true;
    }
}
