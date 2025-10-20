using AIFramework.Telemetry;
using System.Windows;

namespace AIAssistant.UI
{
    public partial class TokenUsageWindow : Window
    {
        private readonly AIAssistant _assistant;

        public TokenUsageWindow(AIAssistant assistant)
        {
            _assistant = assistant;
            InitializeComponent();
            LoadStats();
        }

        private void LoadStats()
        {
            TokenUsageStatistics stats = _assistant.GetTokenUsageStatistics();
            TotalsText.Text = $"Total tokens: {stats.TotalTokens}\nPrompt: {stats.TotalPromptTokens}, Completion: {stats.TotalCompletionTokens}";
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            _assistant.ResetTokenUsageStatistics();
            LoadStats();
        }
    }
}
