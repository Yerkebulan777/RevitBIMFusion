using ExampleModule.ViewModels;

namespace ExampleModule.Views;

public partial class AboutView : FluentWindow
{
    public AboutView(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
