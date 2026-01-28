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

        }

        private void InitializeWindow()
        {
            if (!DesignerHelper.IsInDesignMode)
            {
                ApplicationThemeManager.Apply(this);
            }

            this.MinWidth = 375;
            this.MinHeight = 375;
            this.ShowInTaskbar = false;
            this.ResizeMode = ResizeMode.NoResize;
            this.SizeToContent = SizeToContent.WidthAndHeight;
            this.WindowCornerPreference = WindowCornerPreference.Round;
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            new System.Windows.Interop.WindowInteropHelper(this) { Owner = Autodesk.Windows.ComponentManager.ApplicationWindow };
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
