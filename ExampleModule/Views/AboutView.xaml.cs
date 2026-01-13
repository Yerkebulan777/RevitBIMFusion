using ExampleModule.ViewModels;
using System.Windows;

namespace ExampleModule.Views;

public partial class AboutView : Window
{
    public AboutView(AboutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
