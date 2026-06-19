using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class DialogHelper
{
    /// <summary>Показывает информационное сообщение.</summary>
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

    /// <summary>Показывает сообщение об ошибке.</summary>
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
