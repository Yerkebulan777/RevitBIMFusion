using System.Windows;
using SiteLayout.ViewModels;

namespace SiteLayout.Views
{
    public partial class MassParametersWindow : Window
    {
        public MassParametersViewModel ViewModel { get; }

        public MassParametersWindow(MassParametersViewModel viewModel)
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
