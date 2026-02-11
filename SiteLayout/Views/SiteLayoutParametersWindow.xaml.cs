using SiteLayout.ViewModels;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Wpf.Ui.Appearance;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace SiteLayout.Views
{
    public partial class SiteLayoutParametersWindow : Window
    {
        private static readonly Regex NumericTextRegex = new(@"^[0-9]*$", RegexOptions.Compiled);

        public SiteLayoutParametersViewModel ViewModel { get; }
        public SiteLayoutParametersWindow(SiteLayoutParametersViewModel viewModel)
        {
            InitializeComponent();
            InitializeWindow();
            Loaded += OnWindowLoaded;

            ViewModel = viewModel;
            DataContext = viewModel;

            ApplicationThemeManager.Apply(this);

        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            UpdateLayout();

            RootGrid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            Size desiredSize = RootGrid.DesiredSize;
            Size chromeSize = GetWindowChromeSize();
            Thickness margin = RootGrid.Margin;

            SizeToContent = SizeToContent.Manual;
            Width = desiredSize.Width + margin.Left + margin.Right + chromeSize.Width;
            Height = desiredSize.Height + margin.Top + margin.Bottom + chromeSize.Height;
        }

        private Size GetWindowChromeSize()
        {
            Thickness frame = SystemParameters.WindowNonClientFrameThickness;
            double captionHeight = SystemParameters.WindowCaptionHeight;

            double chromeWidth = frame.Left + frame.Right;
            double chromeHeight = frame.Top + frame.Bottom + captionHeight;

            return new Size(chromeWidth, chromeHeight);
        }

        private void InitializeWindow()
        {
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            new System.Windows.Interop.WindowInteropHelper(this)
            {
                Owner = Autodesk.Windows.ComponentManager.ApplicationWindow
            };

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

        private void NumericTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (sender is TextBox textBox)
            {
                string proposedText = GetProposedText(textBox, e.Text);
                e.Handled = !IsNumericText(proposedText);
            }
        }

        private void NumericTextBox_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (sender is not TextBox textBox)
            {
                e.CancelCommand();
                return;
            }

            if (!e.DataObject.GetDataPresent(DataFormats.Text))
            {
                e.CancelCommand();
                return;
            }

            string pastedText = e.DataObject.GetData(DataFormats.Text) as string ?? string.Empty;
            string proposedText = GetProposedText(textBox, pastedText);

            if (!IsNumericText(proposedText))
            {
                e.CancelCommand();
            }
        }

        private static bool IsNumericText(string text)
        {
            return NumericTextRegex.IsMatch(text);
        }

        private static string GetProposedText(TextBox textBox, string newText)
        {
            string currentText = textBox.Text ?? string.Empty;

            int selectionStart = textBox.SelectionStart;
            int selectionLength = textBox.SelectionLength;

            return currentText.Remove(selectionStart, selectionLength).Insert(selectionStart, newText);
        }



    }
}
