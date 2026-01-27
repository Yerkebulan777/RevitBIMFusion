using ExampleModule.ViewModels;
using Wpf.Ui.Controls;

namespace ExampleModule.Views;

public partial class AboutView : FluentWindow
{
    public AboutView(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
