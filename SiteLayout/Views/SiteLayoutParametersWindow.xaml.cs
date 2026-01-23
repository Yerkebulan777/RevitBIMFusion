using SiteLayout.ViewModels;
using System.Windows;

using RespectUI.Controls;

namespace SiteLayout.Views
{
    public partial class SiteLayoutParametersWindow : FluentWindow
    {
        public SiteLayoutParametersViewModel ViewModel { get; }
        public SiteLayoutParametersWindow(SiteLayoutParametersViewModel viewModel)
        {
            InitializeComponent();
            ViewModel = viewModel;
            DataContext = ViewModel;
        }
        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
