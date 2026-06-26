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
        StringBuilder messageBuilder = new();
        try
        {
            string dialogId = args.DialogId;
            bool isTaskDialog = args is TaskDialogShowingEventArgs;
            (int dialogResult, string resultReason, bool isKnownDialog) = GetDialogDecision(dialogId, isTaskDialog);

            _ = messageBuilder.AppendLine($"DialogId: {dialogId}");
            _ = messageBuilder.AppendLine("DialogKind: " + GetDialogKind(args));
            _ = messageBuilder.AppendLine("SelectedResult: " + dialogResult);
            _ = messageBuilder.AppendLine("ResultReason: " + resultReason);

            if (args is TaskDialogShowingEventArgs taskEventArgs)
            {
                _ = messageBuilder.AppendLine("\tMessage: " + taskEventArgs.Message);
            }
            else if (args is MessageBoxShowingEventArgs messageEventArgs)
            {
                _ = messageBuilder.AppendLine("\tMessage: " + messageEventArgs.Message);
                _ = messageBuilder.AppendLine("\tDialogType: " + messageEventArgs.DialogType);
            }

            if (!isKnownDialog)
            {
                _ = messageBuilder.AppendLine("Unknown dialog: using fallback OK");
            }

            if (args.OverrideResult(dialogResult))
            {
                _ = messageBuilder.AppendLine("Send key: " + dialogResult);
            }
            else
            {
                _ = messageBuilder.AppendLine("OverrideResult rejected: " + dialogResult);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _ = messageBuilder.AppendLine("Caught exception in dialog event handler!");
            _ = messageBuilder.AppendLine("SendExceptionAsync message: " + ex.Message);
        }

        return messageBuilder.ToString();
    }

    public static string WithDialogBoxShowingHandler(UIApplication uiapp, Func<string> action)
        => WithDialogBoxShowingHandler(uiapp, logger: null, action);

    /// <summary>Выполняет действие, перехватывая диалоги Revit, и пишет их в лог.</summary>
    public static string WithDialogBoxShowingHandler(UIApplication uiapp, ILogger? logger, Func<string> action)
    {
        string dialogOutput = string.Empty;

        void dialogShowingEventHandler(object? sender, DialogBoxShowingEventArgs e)
        {
            string output = HandleDialogShowingEvent(sender, e);

            if (string.IsNullOrWhiteSpace(output))
            {
                return;
            }

            dialogOutput += "\n DialogEventHandler: " + output;

            if (logger is null)
            {
                return;
            }

            try
            {
                LogLevel level = e is TaskDialogShowingEventArgs ? LogLevel.Warning : LogLevel.Error;
                logger.Log(level, "Revit dialog suppressed: {DialogOutput}", output);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Логирование не должно падать из Revit event handler.
                dialogOutput += "\n DialogEventHandler logging failed: " + ex.Message;
            }
        }

        uiapp.DialogBoxShowing += dialogShowingEventHandler;

        try
        {
            return action() + dialogOutput;
        }
        finally
        {
            uiapp.DialogBoxShowing -= dialogShowingEventHandler;
        }
    }

    private static (int Result, string Reason, bool IsKnown) GetDialogDecision(string dialogId, bool isTaskDialog)
    {
        if (!isTaskDialog)
        {
            return (IdOk, "default OK for non-TaskDialog", true);
        }

        return dialogId switch
        {
            "TaskDialog_Missing_Third_Party_Updater" => (1002, "continue without third-party updater", true),
            "TaskDialog_Location_Position_Changed" => (1002, "keep opened model location state", true),
            _ => (IdOk, "fallback OK for unknown TaskDialog", false),
        };
    }

    private static string GetDialogKind(DialogBoxShowingEventArgs args)
        => args is TaskDialogShowingEventArgs
            ? "TaskDialog"
            : args is MessageBoxShowingEventArgs ? "MessageBox" : "DialogBox";
}
