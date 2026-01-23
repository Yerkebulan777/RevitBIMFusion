using AIManager.Services;
using AIManager.Telemetry;
using System.Windows;

using RespectUI.Controls;

namespace AIAssistant.Views
{
    public partial class TokenUsageWindow : FluentWindow
    {
        private readonly IModelManagerService _modelService;

        public TokenUsageWindow(IModelManagerService modelService)
        {
            _modelService = modelService;
            InitializeComponent();
            LoadStats();
        }

        private void LoadStats()
        {
            TokenUsageStatistics stats = _modelService.GetTokenUsageStatistics();
            TotalsText.Text = $"Total tokens: {stats.TotalTokens}\nPrompt: {stats.TotalPromptTokens}, Completion: {stats.TotalCompletionTokens}";
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            _modelService.ResetTokenUsageStatistics();
            LoadStats();
        }
    }
}
