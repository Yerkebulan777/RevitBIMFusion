using System;
using System.IO;
using System.Windows;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Handlers;
using PdfTableExtractor.Models;
using PdfTableExtractor.Services.Conversion;
using PdfTableExtractor.Services.Revit;
using PdfTableExtractor.Services.UI;
using PdfTableExtractor.Services.Workflow;
using PdfTableExtractor.Views.ViewModels;
using RevitUtils;

using RespectUI.Controls;

namespace PdfTableExtractor.Views;

public partial class AddPdfWindow : FluentWindow
{
    private readonly ExternalEvent _applyDataEvent;
    private readonly ApplyExcelDataHandler _applyDataHandler;
    private readonly AddPdfViewModel _viewModel;
    private readonly ILogger<AddPdfWindow> _logger;

    public AddPdfWindow(Document document, ExtractionOptions options, ILoggerFactory loggerFactory)
    {
        if (document == null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        if (loggerFactory == null)
        {
            throw new ArgumentNullException(nameof(loggerFactory));
        }

        _logger = loggerFactory.CreateLogger<AddPdfWindow>();

        WindowFocusManager.SetOwnerWindow(this);
        InitializeComponent();

        IPdfConversionService converter = new PdfToExcelConverter(options, loggerFactory.CreateLogger<PdfToExcelConverter>());
        IRevitParameterProvider parameterProvider = new RevitParameterProvider(loggerFactory.CreateLogger<RevitParameterProvider>());
        PdfImportWorkflow workflow = new(document, parameterProvider, converter, loggerFactory.CreateLogger<PdfImportWorkflow>());

        _applyDataHandler = new ApplyExcelDataHandler(loggerFactory.CreateLogger<ApplyExcelDataHandler>());
        _applyDataEvent = ExternalEvent.Create(_applyDataHandler);

        IDialogService dialogService = new DialogService();
        IFilePickerService filePickerService = new FilePickerService();

        _viewModel = new AddPdfViewModel(workflow, _applyDataHandler, _applyDataEvent, filePickerService, dialogService, loggerFactory.CreateLogger<AddPdfViewModel>());
        _viewModel.RequestClose += OnRequestCloseRequested;

        DataContext = _viewModel;
    }

    private void OnRequestCloseRequested()
    {
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestCloseRequested;
        _applyDataEvent?.Dispose();
        base.OnClosed(e);
    }

    private sealed class FilePickerService : IFilePickerService
    {
        public string? PickPdfFile(string? initialDirectory = null)
        {
            OpenFileDialog dialog = new()
            {
                Filter = "PDF documents (*.pdf)|*.pdf",
                Title = "Select PDF With Revit Schedules",
                CheckFileExists = true,
                CheckPathExists = true
            };

            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            {
                dialog.InitialDirectory = initialDirectory;
            }

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }
    }

    private sealed class DialogService : IDialogService
    {
        public void ShowInfo(string title, string message)
        {
            DialogHelper.ShowInfo(title, message);
        }

        public void ShowWarning(string title, string message)
        {
            DialogHelper.ShowInfo(title, message);
        }

        public void ShowError(string title, string message)
        {
            DialogHelper.ShowError(title, message);
        }
    }
}
