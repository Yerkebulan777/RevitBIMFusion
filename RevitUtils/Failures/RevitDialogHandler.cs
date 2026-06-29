using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Threading;

namespace RevitUtils.Failures;

public static class RevitDialogHandler
{
    public const int IdOk = 1;
    public const int IdCancel = 2;
    public const int IdYes = 6;
    public const int IdNo = 7;
    public const int IdClose = 8;

    /// <summary>Пауза перед закрытием TaskDialog, чтобы пользователь успел прочитать диалог (секунды).</summary>
    private const int TaskDialogDisplayDelaySeconds = 3;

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
            // У Revit API нет свойства Title ни у TaskDialogShowingEventArgs, ни у MessageBoxShowingEventArgs;
            // единственный осмысленный идентификатор диалога — это DialogId (уже выше). Для MessageBox
            // дополнительно выводим числовой DialogType.
            if (args is MessageBoxShowingEventArgs mbArgs)
            {
                _ = messageBuilder.AppendLine("DialogType: " + mbArgs.DialogType);
            }
            _ = messageBuilder.AppendLine("Message: " + GetDialogMessage(args));
            _ = messageBuilder.AppendLine($"Action: {resultReason} (id={dialogResult})");

            // TaskDialog: удержать диалог видимым, чтобы пользователь успел его прочитать,
            // затем закрыть выбранным результатом. MessageBox закрывается сразу.
            if (isTaskDialog)
            {
                Thread.Sleep(TimeSpan.FromSeconds(TaskDialogDisplayDelaySeconds));
            }

            if (args.OverrideResult(dialogResult))
            {
                _ = messageBuilder.AppendLine($"Closed: OverrideResult={dialogResult}");
            }
            else
            {
                _ = messageBuilder.AppendLine($"Closed: OverrideResult rejected (id={dialogResult})");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _ = messageBuilder.AppendLine("Caught exception in dialog event handler!");
            _ = messageBuilder.AppendLine("SendExceptionAsync message: " + ex.Message);
        }

        return messageBuilder.ToString();
    }

    private static string GetDialogMessage(DialogBoxShowingEventArgs args) => args switch
    {
        TaskDialogShowingEventArgs taskArgs => taskArgs.Message ?? string.Empty,
        MessageBoxShowingEventArgs msgArgs => msgArgs.Message ?? string.Empty,
        _ => "(unknown dialog kind)",
    };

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
