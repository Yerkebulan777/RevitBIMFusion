using AIFramework.Telemetry;
using AIModelManager.Models;

namespace AIModelManager.Services
{
    /// <summary>
    /// Public interface for consuming AI model services from other modules
    /// </summary>
    public interface IModelManagerService
    {
        /// <summary>
        /// Get all registered AI models
        /// </summary>
        IEnumerable<AIModel> GetAllModels();

        /// <summary>
        /// Get only enabled AI models
        /// </summary>
        IEnumerable<AIModel> GetAvailableModels();

        /// <summary>
        /// Get currently selected model (first enabled model)
        /// </summary>
        AIModel? GetSelectedModel();

        /// <summary>
        /// Get AI response for given input using specified model
        /// </summary>
        Task<string> GetResponseAsync(string input, AIModel model);

        /// <summary>
        /// Get token usage statistics
        /// </summary>
        TokenUsageStatistics GetTokenUsageStatistics();

        /// <summary>
        /// Reset token usage statistics
        /// </summary>
        void ResetTokenUsageStatistics();

        /// <summary>
        /// Save token usage statistics to file
        /// </summary>
        void SaveTokenUsageStatistics(string filePath);

        /// <summary>
        /// Show model management window
        /// </summary>
        void ShowModelManagementWindow();
    }
}
