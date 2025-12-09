using Autodesk.Revit.UI;
using CommonUtils;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PdfTableExtractor.Handlers;
using PdfTableExtractor.Models;
using PdfTableExtractor.Services.UI;
using PdfTableExtractor.Services.Workflow;
using System.Collections.ObjectModel;
using System.IO;

namespace PdfTableExtractor.Views.ViewModels;

public sealed class AddPdfViewModel : ObservableObject
{
    private readonly PdfImportWorkflow _workflow;
    private readonly ApplyExcelDataHandler _applyHandler;
    private readonly ExternalEvent _applyEvent;
    private readonly IFilePickerService _filePicker;
    private readonly IDialogService _dialogService;
    private readonly ILogger<AddPdfViewModel> _logger;
    private ConversionResult? _lastConversion;
    private RevitParameterInfo? _selectedParameter;
    private string? _selectedPdfPath;
    private bool _isProcessing;
    private string _progressText = string.Empty;

    public AddPdfViewModel(
        PdfImportWorkflow workflow,
        ApplyExcelDataHandler applyHandler,
        ExternalEvent applyEvent,
        IFilePickerService filePicker,
        IDialogService dialogService,
        ILogger<AddPdfViewModel> logger)
    {
        _workflow = workflow ?? throw new ArgumentNullException(nameof(workflow));
        _applyHandler = applyHandler ?? throw new ArgumentNullException(nameof(applyHandler));
        _applyEvent = applyEvent ?? throw new ArgumentNullException(nameof(applyEvent));
        _filePicker = filePicker ?? throw new ArgumentNullException(nameof(filePicker));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        Parameters = [];

        SelectPdfCommand = new RelayCommand(OnSelectPdf, () => !IsProcessing);
        ProcessPdfCommand = new AsyncRelayCommand(ProcessPdfAsync, CanProcessPdf);
        ApplyExcelCommand = new RelayCommand(ApplyExcelData, CanApplyExcel);
        CloseCommand = new RelayCommand(() => RequestClose?.Invoke());

        LoadParameters();
        UpdateCommandStates();
    }

    public event Action? RequestClose;

    public ObservableCollection<RevitParameterInfo> Parameters { get; }

    public RevitParameterInfo? SelectedParameter
    {
        get => _selectedParameter;
        set
        {
            if (SetProperty(ref _selectedParameter, value))
            {
                UpdateCommandStates();
            }
        }
    }

    public string? SelectedPdfPath
    {
        get => _selectedPdfPath;
        private set
        {
            if (string.Equals(_selectedPdfPath, value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (SetProperty(ref _selectedPdfPath, value))
            {
                OnPropertyChanged(nameof(PdfDisplayName));
                OnPropertyChanged(nameof(PdfToolTip));
                UpdateCommandStates();
            }
        }
    }

    public string PdfDisplayName => string.IsNullOrWhiteSpace(SelectedPdfPath)
        ? "Select PDF file..."
        : Path.GetFileName(SelectedPdfPath);

    public string? PdfToolTip => SelectedPdfPath;

    public bool IsProcessing
    {
        get => _isProcessing;
        private set
        {
            if (SetProperty(ref _isProcessing, value))
            {
                OnPropertyChanged(nameof(IsProgressVisible));
                UpdateCommandStates();
            }
        }
    }

    public string ProgressText
    {
        get => _progressText;
        private set
        {
            if (string.Equals(_progressText, value, StringComparison.Ordinal))
            {
                return;
            }

            if (SetProperty(ref _progressText, value))
            {
                OnPropertyChanged(nameof(IsProgressVisible));
            }
        }
    }

    public bool IsProgressVisible => IsProcessing && !string.IsNullOrWhiteSpace(ProgressText);

    public IRelayCommand SelectPdfCommand { get; }

    public IAsyncRelayCommand ProcessPdfCommand { get; }

    public IRelayCommand ApplyExcelCommand { get; }

    public IRelayCommand CloseCommand { get; }

    private void LoadParameters()
    {
        try
        {
            IReadOnlyList<RevitParameterInfo> parameters = _workflow.LoadParameters();

            Parameters.Clear();

            foreach (RevitParameterInfo parameter in parameters)
            {
                Parameters.Add(parameter);
            }

            SelectedParameter = Parameters.FirstOrDefault();

            if (Parameters.Count == 0)
            {
                _dialogService.ShowWarning("No Parameters Found", "No writable text parameters were found in the current document.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load Revit parameters for AddPdfViewModel.");
            _dialogService.ShowError("Parameter Error", ex.Message);
        }
    }

    private void OnSelectPdf()
    {
        try
        {
            string? selectedPath = _filePicker.PickPdfFile(Path.GetDirectoryName(SelectedPdfPath));

            if (!string.IsNullOrWhiteSpace(selectedPath))
            {
                SelectedPdfPath = selectedPath;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while selecting PDF file.");
            _dialogService.ShowError("File Selection Error", ex.Message);
        }
    }

    private async Task ProcessPdfAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedPdfPath))
        {
            _dialogService.ShowError("Missing PDF", "Please select a PDF file first.");
            return;
        }

        if (!GlobalConfig.IsDebugMode && SelectedParameter?.Definition is null)
        {
            _dialogService.ShowError("Missing Parameter", "Please select a target parameter before processing the PDF.");
            return;
        }

        try
        {
            IsProcessing = true;
            ProgressText = "InitializingвЂ¦";

            Progress<string> progress = new(status => ProgressText = status);

            ConversionResult conversion = await Task.Run(() => _workflow.ConvertPdf(SelectedPdfPath!, progress)).ConfigureAwait(true);

            _lastConversion = conversion;

            if (conversion.Success)
            {
                _dialogService.ShowInfo(
                    "Conversion Complete",
                    $"Excel file created:\n{conversion.ExcelPath}\n\nTables exported: {conversion.TableCount}");
            }
            else
            {
                string message = string.IsNullOrWhiteSpace(conversion.ErrorMessage)
                    ? "PDF processing did not produce any tables."
                    : conversion.ErrorMessage!;

                _dialogService.ShowError("Conversion Failed", message);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while converting PDF for Revit.");
            _dialogService.ShowError("Processing Error", ex.Message);
        }
        finally
        {
            IsProcessing = false;
            ProgressText = string.Empty;
            UpdateCommandStates();
        }
    }

    private void ApplyExcelData()
    {
        if (_lastConversion?.Success != true || string.IsNullOrWhiteSpace(_lastConversion.ExcelPath))
        {
            _dialogService.ShowError("No Excel Data", "Run PDF processing successfully before applying data to Revit.");
            return;
        }

        if (SelectedParameter?.Definition is null)
        {
            _dialogService.ShowError("Missing Parameter", "Select a target parameter before applying Excel data.");
            return;
        }

        try
        {
            _applyHandler.Prepare(_lastConversion.ExcelPath, SelectedParameter.Definition);
            _ = _applyEvent.Raise();
            _dialogService.ShowInfo("Applying Data", "Revit will apply the Excel data shortly. Check the Revit status bar for progress.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to apply Excel data to Revit.");
            _dialogService.ShowError("Apply Error", ex.Message);
        }
    }

    private bool CanProcessPdf()
    {
        return !IsProcessing && !string.IsNullOrWhiteSpace(SelectedPdfPath) && (GlobalConfig.IsDebugMode || SelectedParameter?.Definition is not null);
    }

    private bool CanApplyExcel()
    {
        return !IsProcessing
            && _lastConversion?.Success == true
            && !string.IsNullOrWhiteSpace(_lastConversion.ExcelPath)
            && (GlobalConfig.IsDebugMode || SelectedParameter?.Definition is not null);
    }

    private void UpdateCommandStates()
    {
        SelectPdfCommand.NotifyCanExecuteChanged();
        ProcessPdfCommand.NotifyCanExecuteChanged();
        ApplyExcelCommand.NotifyCanExecuteChanged();
    }
}
