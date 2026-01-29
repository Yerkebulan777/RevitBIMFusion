using SiteLayout.ViewModels;
using System.Windows;
using Wpf.Ui.Appearance;

namespace SiteLayout.Views
{
    public partial class SiteLayoutParametersWindow : Window
    {
        public SiteLayoutParametersViewModel ViewModel { get; }
        public SiteLayoutParametersWindow(SiteLayoutParametersViewModel viewModel)
        {
            InitializeComponent();
            InitializeWindow();

            ViewModel = viewModel;
            DataContext = viewModel;

            ApplicationThemeManager.Apply(this);

        }

        private void InitializeWindow()
        {
            Width = 500;
            Height = 600;
            MinWidth = 500;
            MaxWidth = 600;
            MinHeight = 600;
            MaxHeight = 700;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _ = new System.Windows.Interop.WindowInteropHelper(this) { Owner = Autodesk.Windows.ComponentManager.ApplicationWindow };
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
