using AIManager.Models;
using AIManager.Services;
using RespectUI.Controls;
using System.Windows;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;

namespace AIManager.Views
{
    public partial class ApiKeyDialog : FluentWindow
    {
        private readonly AIModel _model;

        public ApiKeyDialog(AIModel model)
        {
            _model = model;
            InitializeComponent();

            DataContext = new { ModelInfo = $"API Key for {_model.Name} ({_model.Provider})" };

            string? existingKey = ModelRepository.Instance.GetDecryptedApiKey(_model);
            if (!string.IsNullOrEmpty(existingKey))
            {
                ApiKeyPasswordBox.Password = existingKey;
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string apiKey = ApiKeyPasswordBox.Password.Trim();

            if (string.IsNullOrEmpty(apiKey))
            {
                _ = MessageBox.Show("Please enter API key", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ModelRepository.Instance.SetEncryptedApiKey(_model, apiKey);
            ModelRepository.Instance.SaveModels();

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
