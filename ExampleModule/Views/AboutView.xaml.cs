using ExampleModule.ViewModels;

using RespectUI.Controls;

namespace ExampleModule.Views;

public partial class AboutView : FluentWindow
{
    public AboutView(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
