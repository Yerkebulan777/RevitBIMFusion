using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RevitUtils.Failures;

public sealed class RevitDialogMonitor : IDisposable
{
    private const string ButtonClassName = "Button";
    private const string DialogClassName = "#32770";
    private const string DirectUiClassName = "DirectUIHWND";
    private const string StaticClassName = "Static";
    private const string NotifySinkClassName = "CtrlNotifySink";
    private const int AutoClickDelaySeconds = 5;
    private const int BmClick = 0x00F5;
    private const int DcHasDefId = 0x534B;
    private const int DmGetDefId = 0x0400;
    private const int PollIntervalMilliseconds = 250;
    private const int TextBufferSize = 8193;

    // "Обновление модели" (сообщение о версии центральной модели): единственная кнопка
    // "Отменить обновление" всегда задизейблена, кликать нечего — оставляем диалог как есть.
    private static readonly string[] ExcludedDialogTitles = ["Обновление модели"];

    private static readonly string[] KnownButtonTexts =
    [
        "OK",
        "Close",
        "Continue",
        "Open",
        "Always Load",
        "Ignore and open the project",
        "Игнорировать и продолжить открытие проекта",
        "No",
        "Do not save the project",
        "Relinquish all elements and worksets",
        "Relinquish elements and worksets",
    ];

    private readonly UIApplication _application;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly ILogger _logger;
    private readonly Task _monitorTask;
    private readonly ConcurrentQueue<DialogEventInfo> _pendingEvents = new();
    private bool _disposed;

    public RevitDialogMonitor(UIApplication application, ILogger logger)
    {
        _application = application;
        _logger = logger;
        _application.DialogBoxShowing += OnDialogShowing;
        _monitorTask = Task.Run(() => MonitorLoop(_cancellation.Token));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _application.DialogBoxShowing -= OnDialogShowing;
        _cancellation.Cancel();

        try
        {
            if (!_monitorTask.Wait(TimeSpan.FromSeconds(1)))
            {
                _logger.LogWarning("Revit dialog monitor did not stop within one second");
            }
        }
        catch (AggregateException ex)
        {
            _logger.LogError(ex.Flatten(), "Revit dialog monitor stopped with an error");
        }
        finally
        {
            _cancellation.Dispose();
        }
    }

    internal static int? GetPreferredControlId(string dialogId) => dialogId switch
    {
        "TaskDialog_Missing_Third_Party_Updater" => 1001,
        "TaskDialog_Location_Position_Changed" => 1002,
        _ => null,
    };

    internal static DialogButtonInfo? SelectButton(IReadOnlyList<DialogButtonInfo> buttons, int? preferredControlId, int? defaultControlId)
    {
        DialogButtonInfo[] available = buttons.Where(button => button.IsEnabled && button.IsVisible).ToArray();

        DialogButtonInfo? selected = FindSingleByControlId(available, preferredControlId)
            ?? FindSingleByControlId(available, defaultControlId);

        if (selected is not null || available.Length == 1)
        {
            return selected ?? available[0];
        }

        foreach (string knownText in KnownButtonTexts)
        {
            DialogButtonInfo[] matches = available
                .Where(button => string.Equals(NormalizeButtonText(button.Text), knownText, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (matches.Length == 1)
            {
                return matches[0];
            }
        }

        return null;
    }

    private static DialogButtonInfo? FindSingleByControlId(IReadOnlyList<DialogButtonInfo> buttons, int? controlId)
    {
        if (!controlId.HasValue)
        {
            return null;
        }

        DialogButtonInfo[] matches = buttons.Where(button => button.ControlId == controlId.Value).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static string NormalizeButtonText(string text) => text.Replace("&", string.Empty).Trim();

    private void OnDialogShowing(object? _, DialogBoxShowingEventArgs args)
    {
        var dialogEvent = new DialogEventInfo(
            args.DialogId,
            GetDialogKind(args),
            GetDialogMessage(args),
            args is MessageBoxShowingEventArgs messageBox ? messageBox.DialogType.ToString() : null,
            GetPreferredControlId(args.DialogId));

        _pendingEvents.Enqueue(dialogEvent);
        _logger.LogWarning(
            "Revit dialog requested: DialogId={DialogId}, Kind={Kind}, Message={Message}, DialogType={DialogType}, PreferredControlId={PreferredControlId}",
            dialogEvent.DialogId,
            dialogEvent.Kind,
            dialogEvent.Message,
            dialogEvent.DialogType,
            dialogEvent.PreferredControlId);
    }

    private void MonitorLoop(CancellationToken cancellationToken)
    {
        try
        {
            var states = new Dictionary<IntPtr, DialogWindowState>();
            int processId = Process.GetCurrentProcess().Id;

            while (!cancellationToken.WaitHandle.WaitOne(PollIntervalMilliseconds))
            {
                PollDialogs(processId, states);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Revit dialog monitor failed");
        }
    }

    private void PollDialogs(int processId, Dictionary<IntPtr, DialogWindowState> states)
    {
        IntPtr[] windows = FindDialogWindows(processId).ToArray();
        var visibleHandles = new HashSet<IntPtr>(windows);

        foreach (IntPtr window in windows)
        {
            if (!states.TryGetValue(window, out DialogWindowState? state))
            {
                _ = _pendingEvents.TryDequeue(out DialogEventInfo? dialogEvent);
                state = new DialogWindowState(DateTime.UtcNow, dialogEvent, GetWindowText(window));
                states.Add(window, state);
                LogDialogWindow(window, dialogEvent);
            }

            DialogButtonInfo[] buttons = FindButtons(window).ToArray();
            LogNewControls(window, state, buttons);

            if (!state.AutoClickAttempted
                && !ExcludedDialogTitles.Contains(state.Title)
                && DateTime.UtcNow - state.DetectedAtUtc >= TimeSpan.FromSeconds(AutoClickDelaySeconds))
            {
                AutoClick(window, state, buttons);
            }
        }

        foreach (IntPtr closedHandle in states.Keys.Where(handle => !visibleHandles.Contains(handle)).ToArray())
        {
            _ = states.Remove(closedHandle);
        }
    }

    private void AutoClick(IntPtr window, DialogWindowState state, IReadOnlyList<DialogButtonInfo> buttons)
    {
        if (buttons.Count == 0)
        {
            return;
        }

        state.AutoClickAttempted = true;
        int? defaultControlId = GetDefaultControlId(window);
        DialogButtonInfo? button = SelectButton(buttons, state.DialogEvent?.PreferredControlId, defaultControlId);

        if (button is null)
        {
            _logger.LogWarning(
                "Revit dialog left open: no unambiguous button after {DelaySeconds} seconds, Hwnd={DialogHwnd}, ButtonCount={ButtonCount}",
                AutoClickDelaySeconds,
                FormatHandle(window),
                buttons.Count);
            return;
        }

        _logger.LogWarning(
            "Auto-clicking Revit dialog button after {DelaySeconds} seconds: Text={ButtonText}, ControlId={ControlId}, Hwnd={ButtonHwnd}",
            AutoClickDelaySeconds,
            button.Text,
            button.ControlId,
            FormatHandle(button.Handle));
        _ = SendMessage(button.Handle, BmClick, IntPtr.Zero, IntPtr.Zero);
    }

    private void LogDialogWindow(IntPtr window, DialogEventInfo? dialogEvent)
    {
        _logger.LogWarning(
            "Revit dialog visible: Title={Title}, Hwnd={DialogHwnd}, DialogId={DialogId}",
            GetWindowText(window),
            FormatHandle(window),
            dialogEvent?.DialogId);
    }

    private void LogNewControls(IntPtr window, DialogWindowState state, IReadOnlyList<DialogButtonInfo> buttons)
    {
        foreach (DialogButtonInfo button in buttons.Where(button => state.LoggedControls.Add(button.Handle)))
        {
            _logger.LogWarning(
                "Revit dialog button: DialogHwnd={DialogHwnd}, Text={ButtonText}, ControlId={ControlId}, Hwnd={ButtonHwnd}, Enabled={Enabled}, Visible={Visible}",
                FormatHandle(window),
                button.Text,
                button.ControlId,
                FormatHandle(button.Handle),
                button.IsEnabled,
                button.IsVisible);
        }

        foreach (IntPtr textControl in FindChildWindows(window, StaticClassName)
                     .Where(state.LoggedControls.Add))
        {
            string text = GetWindowText(textControl);
            if (!string.IsNullOrWhiteSpace(text))
            {
                _logger.LogWarning(
                    "Revit dialog text: DialogHwnd={DialogHwnd}, Hwnd={TextHwnd}, Text={Text}",
                    FormatHandle(window),
                    FormatHandle(textControl),
                    text);
            }
        }
    }

    private static IEnumerable<IntPtr> FindDialogWindows(int processId)
    {
        foreach (IntPtr window in FindChildWindows(IntPtr.Zero, DialogClassName))
        {
            _ = GetWindowThreadProcessId(window, out uint windowProcessId);
            if (windowProcessId == processId && IsWindowEnabled(window) && IsWindowVisible(window))
            {
                yield return window;
            }
        }
    }

    private static IEnumerable<DialogButtonInfo> FindButtons(IntPtr dialog)
    {
        var handles = new HashSet<IntPtr>(FindChildWindows(dialog, ButtonClassName));

        foreach (IntPtr directUi in FindChildWindows(dialog, DirectUiClassName))
        {
            foreach (IntPtr notifySink in FindChildWindows(directUi, NotifySinkClassName))
            {
                handles.UnionWith(FindChildWindows(notifySink, ButtonClassName));
            }
        }

        foreach (IntPtr handle in handles)
        {
            yield return new DialogButtonInfo(
                handle,
                GetDlgCtrlID(handle),
                GetWindowText(handle),
                IsWindowEnabled(handle),
                IsWindowVisible(handle));
        }
    }

    private static IEnumerable<IntPtr> FindChildWindows(IntPtr parent, string className)
    {
        IntPtr child = IntPtr.Zero;
        while ((child = FindWindowEx(parent, child, className, null)) != IntPtr.Zero)
        {
            yield return child;
        }
    }

    private static int? GetDefaultControlId(IntPtr dialog)
    {
        long result = SendMessage(dialog, DmGetDefId, IntPtr.Zero, IntPtr.Zero).ToInt64();
        return ((result >> 16) & 0xFFFF) == DcHasDefId ? (int)(result & 0xFFFF) : null;
    }

    private static string GetDialogKind(DialogBoxShowingEventArgs args)
        => args is TaskDialogShowingEventArgs
            ? "TaskDialog"
            : args is MessageBoxShowingEventArgs ? "MessageBox" : "DialogBox";

    private static string GetDialogMessage(DialogBoxShowingEventArgs args) => args switch
    {
        TaskDialogShowingEventArgs taskDialog => taskDialog.Message ?? string.Empty,
        MessageBoxShowingEventArgs messageBox => messageBox.Message ?? string.Empty,
        _ => string.Empty,
    };

    private static string GetWindowText(IntPtr window)
    {
        var text = new StringBuilder(TextBufferSize);
        _ = GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    private static string FormatHandle(IntPtr handle) => $"0x{handle.ToInt64():X}";

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string? windowName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetDlgCtrlID(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    private sealed class DialogWindowState(DateTime detectedAtUtc, DialogEventInfo? dialogEvent, string title)
    {
        public DateTime DetectedAtUtc { get; } = detectedAtUtc;
        public DialogEventInfo? DialogEvent { get; } = dialogEvent;
        public string Title { get; } = title;
        public HashSet<IntPtr> LoggedControls { get; } = [];
        public bool AutoClickAttempted { get; set; }
    }

    private sealed record DialogEventInfo(string DialogId, string Kind, string Message, string? DialogType, int? PreferredControlId);
}

internal sealed record DialogButtonInfo(IntPtr Handle, int ControlId, string Text, bool IsEnabled, bool IsVisible);
