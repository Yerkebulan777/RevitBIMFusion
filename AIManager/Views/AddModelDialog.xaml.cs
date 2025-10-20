using System;
using System.Linq;
using System.Windows;
using AIModelManager.Models;
using AIModelManager.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;

namespace AIModelManager.Views
{
    public partial class AddModelDialog : Window
    {
        private readonly ModelManager _modelManager;

        public AddModelDialog()
        {
            _modelManager = ModelManager.Instance;
            InitializeComponent();

            ProviderComboBox.ItemsSource = Enum.GetValues(typeof(ModelProvider)).Cast<ModelProvider>();
            ProviderComboBox.SelectedItem = ModelProvider.OpenAI;
        }

        private void ProviderComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (ProviderComboBox.SelectedItem is ModelProvider provider)
            {
                string placeholder = provider switch
                {
                    ModelProvider.OpenAI => "gpt-4o, gpt-4, gpt-3.5-turbo",
                    ModelProvider.Claude => "claude-3-5-sonnet-20241022, claude-3-opus-20240229",
                    ModelProvider.Gemini => "gemini-pro, gemini-pro-vision",
                    ModelProvider.Qwen => "qwen-max, qwen-plus",
                    ModelProvider.DeepSeek => "deepseek-chat, deepseek-coder",
                    ModelProvider.Local => "path/to/model.gguf",
                    _ => string.Empty,
                };
                ModelIdentifierTextBox.ToolTip = $"Examples: {placeholder}";
            }
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            string name = ModelNameTextBox.Text.Trim();
            string identifier = ModelIdentifierTextBox.Text.Trim();

            if (string.IsNullOrEmpty(name))
            {
                _ = MessageBox.Show("Please enter model name.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(identifier))
            {
                _ = MessageBox.Show("Please enter model identifier.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ModelProvider? provider = ProviderComboBox.SelectedItem as ModelProvider?;
            if (!provider.HasValue)
            {
                _ = MessageBox.Show("Please select provider.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            AIModel newModel = new()
            {
                Name = name,
                ModelIdentifier = identifier,
                Provider = provider.Value,
                IsEnabled = true
            };

            if (provider.Value == ModelProvider.Local)
            {
                newModel.ModelPath = identifier;
            }

            _modelManager.AddOrUpdateModel(newModel);

            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
