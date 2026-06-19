using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Microsoft.Extensions.Logging;
using System.Text;

namespace RevitUtils.Failures;

public static class RevitDialogHandler
{
    public const int IdOk = 1;
    public const int IdCancel = 2;
    public const int IdYes = 6;
    public const int IdNo = 7;
    public const int IdClose = 8;

    public static string HandleDialogShowingEvent(object? sender, DialogBoxShowingEventArgs args)
    {
        int dialogResult = IdOk;
        StringBuilder messageBuilder = new();
        try
        {
            string dialogId = args.DialogId;

            _ = messageBuilder.AppendLine($"DialogId: {dialogId}");

            if (args is TaskDialogShowingEventArgs taskEventArgs)
            {
                _ = messageBuilder.AppendLine("\tMessage: " + taskEventArgs.Message);

                if (taskEventArgs.DialogId == "TaskDialog_Missing_Third_Party_Updater")
                {
                    dialogResult = 1001;
                }
                if (taskEventArgs.DialogId == "TaskDialog_Location_Position_Changed")
                {
                    dialogResult = 1002;
                }
            }
            else if (args is MessageBoxShowingEventArgs messageEventArgs)
            {
                _ = messageBuilder.AppendLine("\tMessage: " + messageEventArgs.Message);
                _ = messageBuilder.AppendLine("\tDialogType: " + messageEventArgs.DialogType);
            }

            if (args.OverrideResult(dialogResult))
            {
                _ = messageBuilder.AppendLine("Send key: " + dialogResult);
            }
        }
        catch (Exception ex)
        {
            _ = messageBuilder.AppendLine("Caught exception in dialog event handler!");
            _ = messageBuilder.AppendLine("SendExceptionAsync message: " + ex.Message);
        }

        return messageBuilder.ToString();
    }

    public static string WithDialogBoxShowingHandler(UIApplication uiapp, Func<string> action)
        => WithDialogBoxShowingHandler(uiapp, logger: null, action);

    /// <summary>
    /// Same as <see cref="WithDialogBoxShowingHandler(UIApplication, Func{string})"/>,
    /// but every caught dialog is also emitted through the supplied
    /// <see cref="ILogger"/> (when non-null) so the entry reaches the file
    /// logger even if the caller's <c>result</c> is discarded.
    /// </summary>
    /// <remarks>
    /// TaskDialogs are logged at <see cref="LogLevel.Warning"/> and
    /// plain MessageBox dialogs at <see cref="LogLevel.Error"/>, matching
    /// the typical severity of the underlying Revit failure.
    /// </remarks>
    public static string WithDialogBoxShowingHandler(UIApplication uiapp, ILogger? logger, Func<string> action)
    {
        string result = string.Empty;

        void dialogShowingEventHandler(object? sender, DialogBoxShowingEventArgs e)
        {
            string output = HandleDialogShowingEvent(sender, e);

            if (string.IsNullOrWhiteSpace(output))
            {
                return;
            }

            result += "\n DialogEventHandler: " + output;

            if (logger is null)
            {
                return;
            }

            try
            {
                LogLevel level = e is TaskDialogShowingEventArgs ? LogLevel.Warning : LogLevel.Error;
                logger.Log(level, "Revit dialog suppressed: {DialogOutput}", output);
            }
            catch
            {
                // Logging must never throw out of a Revit event handler.
            }
        }

        uiapp.DialogBoxShowing += dialogShowingEventHandler;

        try
        {
            result = action();
        }
        finally
        {
            uiapp.DialogBoxShowing -= dialogShowingEventHandler;
        }

        return result;
    }
}
