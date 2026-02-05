using SiteLayout.ViewModels;
using System.Windows;
using System.Windows.Data;
using Wpf.Ui.Appearance;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using TextBox = Wpf.Ui.Controls.TextBox;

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
            UpdateFocusedBindingSource();
            ViewModel.ParametersChangedCallback?.Invoke(ViewModel.GetParameters());
            DialogResult = true;
            Close();
        }
        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void UpdateFocusedBindingSource()
        {
            if (System.Windows.Input.FocusManager.GetFocusedElement(this) is DependencyObject focusedElement)
            {
                BindingExpression? binding = focusedElement switch
                {
                    NumberBox numberBox => numberBox.GetBindingExpression(NumberBox.ValueProperty),
                    TextBox textBox => textBox.GetBindingExpression(TextBox.TextProperty),
                    _ => null
                };

                binding?.UpdateSource();
            }
        }



    }
}
