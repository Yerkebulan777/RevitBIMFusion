using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Microsoft.Extensions.Logging;
using System.Text;

namespace RevitUtils.Failures;

public static class RevitDialogHandler
{
    public const int IdOk = 1;
    public const int IdCancel = 2;
    public const int IdRetry = 4;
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
            (int dialogResult, string resultReason) = GetDialogDecision(dialogId, isTaskDialog);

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

            _ = args.OverrideResult(dialogResult)
                ? messageBuilder.AppendLine($"Closed: OverrideResult={dialogResult}")
                : messageBuilder.AppendLine($"Closed: OverrideResult rejected (id={dialogResult})");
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
                // Ошибка журнала не должна покидать обработчик события Revit.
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

    private static (int Result, string Reason) GetDialogDecision(string dialogId, bool isTaskDialog)
    {
        // Особенность Revit: у Dialog_Revit_DocWarnDialog (предупреждения при открытии документа)
        // результат 1 (IDOK) срабатывает как Cancel и прерывает открытие с OperationCanceledException;
        // кнопке «OK» соответствует IDRETRY (4). См. forums.autodesk.com, тема 9752467.
        if (dialogId == "Dialog_Revit_DocWarnDialog")
        {
            return (IdRetry, "proceed past document warning dialog (IDOK cancels the open)");
        }

        if (!isTaskDialog)
        {
            return (IdOk, "default OK for non-TaskDialog");
        }

        return dialogId switch
        {
            "TaskDialog_Missing_Third_Party_Updater" => (1002, "continue without third-party updater"),
            "TaskDialog_Location_Position_Changed" => (1002, "keep opened model location state"),
            _ => (IdOk, "fallback OK for unknown TaskDialog"),
        };
    }

    private static string GetDialogKind(DialogBoxShowingEventArgs args)
        => args is TaskDialogShowingEventArgs
            ? "TaskDialog"
            : args is MessageBoxShowingEventArgs ? "MessageBox" : "DialogBox";
}
