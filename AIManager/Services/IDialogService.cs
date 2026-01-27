using AIManager.Models;

namespace AIManager.Services;

/// <summary>
/// Service for showing dialogs in the application
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Shows the Add Model dialog
    /// </summary>
    /// <returns>True if model was added, false if cancelled</returns>
    bool ShowAddModelDialog();

    /// <summary>
    /// Shows the API Key configuration dialog for a model
    /// </summary>
    /// <param name="model">The model to configure API key for</param>
    /// <returns>True if API key was saved, false if cancelled</returns>
    bool ShowApiKeyDialog(AIModel model);
}
