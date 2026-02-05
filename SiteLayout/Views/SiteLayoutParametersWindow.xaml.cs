using SiteLayout.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace SiteLayout.Views
{
    public partial class SiteLayoutParametersWindow : Window
    {
        private bool _isNumberBoxTextUpdating;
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
            if (FocusManager.GetFocusedElement(this) is not DependencyObject focusedElement)
            {
                return;
            }

            BindingExpression? binding = focusedElement switch
            {
                NumberBox numberBox => numberBox.GetBindingExpression(NumberBox.ValueProperty),
                TextBox textBox => textBox.GetBindingExpression(TextBox.TextProperty),
                _ => null
            };

            binding?.UpdateSource();
        }

        private void NumberBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isNumberBoxTextUpdating)
            {
                return;
            }

            if (sender is NumberBox numberBox && numberBox.IsKeyboardFocused)
            {
                if (numberBox.NumberFormatter is INumberParser)
                {
                    string? text = numberBox.Text?.Trim();

                    _isNumberBoxTextUpdating = true;

                    if (string.IsNullOrEmpty(text))
                    {
                        numberBox.SetCurrentValue(NumberBox.ValueProperty, null);
                    }
                    if (double.TryParse(text, out double value))
                    {
                        numberBox.SetCurrentValue(NumberBox.ValueProperty, value);
                    }

                    _isNumberBoxTextUpdating = false;
                }
            }
        }
    }
}
