using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace SiteLayout.ViewModels;

public partial class SiteLayoutViewModel : ObservableObject
{
    private readonly ILogger<SiteLayoutViewModel> _logger;

    [ObservableProperty]
    private string _projectName = string.Empty;

    [ObservableProperty]
    private string _status = "Ready";

    public SiteLayoutViewModel(ILogger<SiteLayoutViewModel> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [RelayCommand]
    private void ProcessLayout()
    {
        _logger.LogInformation("Processing site layout for project: {ProjectName}", ProjectName);
        Status = "Processing...";
        
        // TODO: Implement actual site layout logic
        
        Status = "Completed";
    }

    [RelayCommand]
    private void Close(System.Windows.Window window)
    {
        window?.Close();
    }
}
