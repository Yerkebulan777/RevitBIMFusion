using SiteLayout.ViewModels;
using System.Windows;
using Wpf.Ui.Appearance;

namespace SiteLayout.Views
{
    public partial class SiteLayoutParametersWindow : Wpf.Ui.Controls.FluentWindow
    {
        public SiteLayoutParametersViewModel ViewModel { get; }
        public SiteLayoutParametersWindow(SiteLayoutParametersViewModel viewModel)
        {
            InitializeComponent();
            ApplicationThemeManager.Apply(this);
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
