using SiteLayout.ViewModels;
using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Designer;

namespace SiteLayout.Views
{
    public partial class SiteLayoutParametersWindow : FluentWindow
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
            Width = 400;
            Height = 400;
            //MinWidth = 400;
            //MaxWidth = 800;
            //MinHeight = 400;
            //MaxHeight = 800;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowCornerPreference = WindowCornerPreference.Round;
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
