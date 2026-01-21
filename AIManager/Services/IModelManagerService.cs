using AIManager.Models;
using AIManager.Telemetry;

namespace AIManager.Services
{
    /// <summary>
    /// Public interface for consuming AI model services from other modules
    /// </summary>
    public interface IModelManagerService
    {
        IEnumerable<AIModel> GetAllModels();
        IEnumerable<AIModel> GetAvailableModels();
        AIModel? GetSelectedModel();
        Task<string> GetResponseAsync(string input, AIModel model);
        TokenUsageStatistics GetTokenUsageStatistics();
        void ResetTokenUsageStatistics();
        void SaveTokenUsageStatistics(string filePath);
        void ShowModelManagementWindow();
    }
}
