using AIManager.Models;
using AIManager.Services;
using RespectUI.Controls;
using System.Windows;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;

namespace AIManager.Views
{
    public partial class AddModelDialog : FluentWindow
    {
        private readonly ModelRepository _modelRepository;

        public AddModelDialog()
        {
            _modelRepository = ModelRepository.Instance;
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
                    ModelProvider.OpenAI => "gpt-4o, gpt-4o-mini",
                    ModelProvider.Claude => "claude-3-5-sonnet-20241022",
                    ModelProvider.Gemini => "gemini-pro",
                    ModelProvider.Qwen => "qwen-max",
                    ModelProvider.DeepSeek => "deepseek-chat",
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

            if (ProviderComboBox.SelectedItem is not ModelProvider provider)
            {
                _ = MessageBox.Show("Please select provider.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            AIModel newModel = new()
            {
                Name = name,
                ModelIdentifier = identifier,
                Provider = provider,
                IsEnabled = true,
                ModelPath = provider == ModelProvider.Local ? identifier : string.Empty
            };

            _modelRepository.AddOrUpdateModel(newModel);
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
