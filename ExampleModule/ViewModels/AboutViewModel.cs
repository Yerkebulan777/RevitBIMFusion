using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ExampleModule.ViewModels;

public partial class AboutViewModel : ObservableObject
{
    [ObservableProperty]
    private string _version = "1.0.0";

    [ObservableProperty]
    private string _description = "Example Service Module for RevitBIMFusion. shows how to implement IServiceModule.";

    public AboutViewModel()
    {
        // Simple version
        Version = "1.0.0";
    }

    [RelayCommand]
    private void Close(System.Windows.Window window)
    {
        window?.Close();
    }

}
