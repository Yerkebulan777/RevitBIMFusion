using AIAssistant.Models;
using AIFramework.Models;
using CommonUtils.Logger;
using System.Windows;
using System.Windows.Input;
using MessageBox = System.Windows.MessageBox;

namespace AIAssistant.UI
{
    public partial class MainWindow : Window
    {
        private readonly AIAssistant _assistant;
        private readonly ModelManager _modelManager;
        private readonly IModuleLogger _logger;

        public MainWindow()
        {
            _logger = ModuleLogger.Create<MainWindow>();
            _modelManager = ModelManager.Instance;
            _assistant = new AIAssistant(_logger.CreateGeneric<AIAssistant>());
            InitializeComponent();
        }

        private async void SendMessage_Click(object sender, RoutedEventArgs e)
        {
            await SendUserMessageAsync();
        }

        private async void UserInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
            {
                e.Handled = true;
                await SendUserMessageAsync();
            }
        }

        private async Task SendUserMessageAsync()
        {
            string input = UserInputBox.Text.Trim();
            if (string.IsNullOrEmpty(input))
            {
                return;
            }

            AIModel? model = GetDefaultModel();
            if (model == null)
            {
                _ = MessageBox.Show("Ни одна из моделей не доступна.");
                return;
            }

            UserInputBox.Clear();
            // TODO: добавить сообщение пользователя в интерфейс

            _ = await _assistant.GetResponseAsync(input, model);
            // TODO: добавить ответ ассистента в интерфейс
        }

        private AIModel? GetDefaultModel()
        {
            return _modelManager.Models.FirstOrDefault(m => m.IsEnabled);
        }

        private void NewConversation_Click(object sender, RoutedEventArgs e)
        {
            // TODO: implement conversations storage; for now just clear messages
            _ = MessageBox.Show("Новый диалог.");
        }

        private void ConversationListView_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            // TODO: загрузить данные диалога
        }
    }
}