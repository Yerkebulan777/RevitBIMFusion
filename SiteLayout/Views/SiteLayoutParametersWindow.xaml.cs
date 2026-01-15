using SiteLayout.ViewModels;
using System.Windows;

namespace SiteLayout.Views
{
    public partial class SiteLayoutParametersWindow : Window
    {
        public SiteLayoutParametersViewModel ViewModel { get; }

        public SiteLayoutParametersWindow(SiteLayoutParametersViewModel viewModel)
        {
            InitializeComponent();
            ViewModel = viewModel;
            DataContext = ViewModel;

            // Диагностика: проверка загрузки сборки
            System.Diagnostics.Debug.WriteLine($"Xceed.Wpf.Toolkit loaded: {typeof(Xceed.Wpf.Toolkit.DoubleUpDown).Assembly.FullName}");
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
