using SiteLayout.ViewModels;
using System.Windows;

namespace SiteLayout.Views;

public partial class SiteLayoutView : Window
{
    public SiteLayoutView(SiteLayoutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
