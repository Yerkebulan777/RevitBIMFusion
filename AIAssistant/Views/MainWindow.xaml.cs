using AIManager.Models;
using AIManager.Services;
using RespectUI.Controls;
using System.Windows;
using System.Windows.Input;
using MessageBox = System.Windows.MessageBox;

namespace AIAssistant.Views
{
    public partial class MainWindow : FluentWindow
    {
        private readonly IModelManagerService _modelService;

        public MainWindow(IModelManagerService modelService)
        {
            _modelService = modelService;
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

            AIModel? model = _modelService.GetSelectedModel();
            if (model == null)
            {
                _ = MessageBox.Show("No model available.");
                return;
            }

            UserInputBox.Clear();
            _ = await _modelService.GetResponseAsync(input, model);
            // TODO: display response in UI
        }

        private void NewConversation_Click(object sender, RoutedEventArgs e)
        {
            _ = MessageBox.Show("New conversation.");
        }

        private void ConversationListView_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            // TODO: load conversation data
        }
    }
}
