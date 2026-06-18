using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class DialogHelper
{
    /// <summary>
    /// Отображает информационное сообщение.
    /// </summary>
    public static void ShowInfo(string title, string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            TaskDialog dialog = new(title)
            {
                MainContent = message,
                MainIcon = TaskDialogIcon.TaskDialogIconInformation,
                CommonButtons = TaskDialogCommonButtons.Ok
            };

            _ = dialog.Show();
        }
    }

    /// <summary>
    /// Отображает сообщение об ошибке.
    /// </summary>
    public static void ShowError(string title, string message, ILogger? logger = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            logger?.LogError(message);

            TaskDialog dialog = new(title)
            {
                MainContent = message,
                MainIcon = TaskDialogIcon.TaskDialogIconWarning,
                CommonButtons = TaskDialogCommonButtons.Ok
            };

            _ = dialog.Show();
        }
    }
}
