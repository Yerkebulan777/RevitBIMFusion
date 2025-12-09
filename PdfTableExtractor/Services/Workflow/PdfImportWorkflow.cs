using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Models;

namespace PdfTableExtractor.Services.Workflow;

/// <summary>
/// Инкапсулирует бизнес-логику окна импорта PDF, чтобы тестировать её независимо от интерфейса.
/// </summary>
public sealed class PdfImportWorkflow
{
    private readonly Document _document;
    private readonly IRevitParameterProvider _parameterProvider;
    private readonly IPdfConversionService _conversionService;
    private readonly ILogger<PdfImportWorkflow> _logger;

    public PdfImportWorkflow(
        Document document,
        IRevitParameterProvider parameterProvider,
        IPdfConversionService conversionService,
        ILogger<PdfImportWorkflow> logger)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _parameterProvider = parameterProvider ?? throw new ArgumentNullException(nameof(parameterProvider));
        _conversionService = conversionService ?? throw new ArgumentNullException(nameof(conversionService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<RevitParameterInfo> LoadParameters()
    {
        IReadOnlyList<RevitParameterInfo> parameters = _parameterProvider.GetTextParameters(_document);

        if (parameters.Count == 0)
        {
            _logger.LogWarning("No writable text parameters were found in the current Revit document.");
        }

        return parameters.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public ConversionResult ConvertPdf(string pdfPath, IProgress<string>? progress = null)
    {
        return string.IsNullOrWhiteSpace(pdfPath)
            ? throw new ArgumentException("PDF path must be provided.", nameof(pdfPath))
            : _conversionService.Convert(pdfPath, progress);
    }
}
