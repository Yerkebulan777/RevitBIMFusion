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
    private const string NotifySinkClassName = "CtrlNotifySink";
    private const int AutoClickDelaySeconds = 3;
    private const int BmClick = 0x00F5;
    private const int DcHasDefId = 0x534B;
    private const int DmGetDefId = 0x0400;
    private const int ChildIdSelf = 0;
    private const int MaxAccessibleChildren = 40;
    private const int MaxAccessibleDepth = 5;
    private const int PollIntervalMilliseconds = 250;
    private const int RoleSystemPushButton = 0x2B;
    private const int TextBufferSize = 8193;
    private const int WmGetText = 0x000D;
    private const int WmGetTextLength = 0x000E;
    private const uint ObjIdClient = 0xFFFFFFFC;

    private static readonly string[] ExcludedDialogTitles = ["Обновление модели"];

    private static readonly HashSet<string> ChromeDialogTexts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Title Bar",
        "TitleBar",
        "System",
        "Application",
        "Dialog",
    };

    private readonly UIApplication _application;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly ILogger _logger;
    private readonly Task _monitorTask;
    private readonly ConcurrentQueue<DialogEventInfo> _pendingEvents = new();
    private bool _disposed;

    /// <param name="enabled">Auto-clicking dialogs is for the unattended worker only; pass false in a user's interactive session.</param>
    public RevitDialogMonitor(UIApplication application, ILogger logger, bool enabled)
    {
        _application = application;
        _logger = logger;

        if (!enabled)
        {
            _monitorTask = Task.CompletedTask;
            return;
        }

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

        if (_monitorTask.IsCompleted)
        {
            try
            {
                _monitorTask.GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                _logger.LogError(ex, "Revit dialog monitor stopped with an error");
            }

            _cancellation.Dispose();
            return;
        }

        _logger.LogWarning("Revit dialog monitor did not stop synchronously; shutdown continues in background");
        _ = _monitorTask.ContinueWith(
            task =>
            {
                try
                {
                    if (task is { IsFaulted: true, Exception: not null })
                    {
                        _logger.LogError(task.Exception.Flatten(), "Revit dialog monitor stopped with an error");
                    }
                }
                finally
                {
                    _cancellation.Dispose();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void OnDialogShowing(object? _, DialogBoxShowingEventArgs args)
    {
        var dialogEvent = new DialogEventInfo(
            args.DialogId,
            GetDialogKind(args),
            GetDialogMessage(args),
            args is MessageBoxShowingEventArgs messageBox ? messageBox.DialogType.ToString() : null,
            DialogButtonSelector.GetPreferredControlId(args.DialogId));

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
            if (!state.BodyLogged)
            {
                LogDialogBody(window, state, buttons);
            }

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
        DialogButtonInfo? button = DialogButtonSelector.SelectButton(buttons, state.DialogEvent?.PreferredControlId, defaultControlId);

        if (button is null)
        {
            _logger.LogWarning(
                "Revit dialog left open: no unambiguous button after {DelaySeconds} seconds, Hwnd={DialogHwnd}, Class={WindowClass}, ButtonCount={ButtonCount}",
                AutoClickDelaySeconds,
                FormatHandle(window),
                GetWindowClassName(window),
                buttons.Count);
            return;
        }

        _logger.LogWarning(
            "Auto-clicking Revit dialog button after {DelaySeconds} seconds: Text={ButtonText}, ControlId={ControlId}, Hwnd={ButtonHwnd}, Class={WindowClass}",
            AutoClickDelaySeconds,
            button.Text,
            button.ControlId,
            FormatHandle(button.Handle),
            GetWindowClassName(button.Handle));
        _ = NativeMethods.SendMessage(button.Handle, BmClick, IntPtr.Zero, IntPtr.Zero);
    }

    private void LogDialogWindow(IntPtr window, DialogEventInfo? dialogEvent)
    {
        _logger.LogWarning(
            "Revit dialog visible: Title={Title}, Hwnd={DialogHwnd}, Class={WindowClass}, DialogId={DialogId}",
            GetWindowText(window),
            FormatHandle(window),
            GetWindowClassName(window),
            dialogEvent?.DialogId);
    }

    private void LogDialogBody(IntPtr window, DialogWindowState state, IReadOnlyList<DialogButtonInfo> buttons)
    {
        var texts = new List<string>();
        var textSeen = new HashSet<string>(StringComparer.Ordinal);
        var buttonNames = new List<string>();
        var buttonSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string title = state.Title;

        void Add(string? text, bool isPushButton)
        {
            if (text is null)
            {
                return;
            }

            string trimmed = text.Trim();
            if (trimmed.Length == 0
                || string.Equals(trimmed, title, StringComparison.Ordinal)
                || ChromeDialogTexts.Contains(trimmed))
            {
                return;
            }

            string normalized = DialogButtonSelector.NormalizeButtonText(trimmed);
            if (isPushButton || DialogButtonSelector.IsChoiceOrKnownButton(normalized))
            {
                if (buttonSeen.Add(normalized))
                {
                    buttonNames.Add(trimmed);
                }

                return;
            }

            if (textSeen.Add(trimmed))
            {
                texts.Add(trimmed);
            }
        }

        for (int i = 0; i < buttons.Count; i++)
        {
            DialogButtonInfo button = buttons[i];
            string normalized = DialogButtonSelector.NormalizeButtonText(button.Text);
            if (normalized.Length == 0 || !buttonSeen.Add(normalized))
            {
                continue;
            }

            string label = button.Text + " [id=" + button.ControlId + ", class=" + GetWindowClassName(button.Handle) + "]";
            if (!button.IsEnabled)
            {
                label += " (disabled)";
            }

            if (!button.IsVisible)
            {
                label += " (hidden)";
            }

            buttonNames.Add(label);
        }

        var accessibleHosts = new List<IntPtr> { window };
        EnumChildProc callback = (hWnd, _) =>
        {
            string className = GetWindowClassName(hWnd);
            if (string.Equals(className, ButtonClassName, StringComparison.Ordinal))
            {
                return true;
            }

            string caption = GetWindowText(hWnd);
            Add(caption.Length > 0 ? caption : GetMessageText(hWnd), false);
            if (string.Equals(className, DirectUiClassName, StringComparison.Ordinal))
            {
                accessibleHosts.Add(hWnd);
            }

            return true;
        };
        _ = NativeMethods.EnumChildWindows(window, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        if (texts.Count == 0)
        {
            Add(state.DialogEvent?.Message, false);
        }

        if (texts.Count == 0)
        {
            for (int i = 0; i < accessibleHosts.Count; i++)
            {
                IAccessible? acc = TryGetAccessible(accessibleHosts[i]);
                if (acc is not null)
                {
                    WalkAccessible(acc, depth: 0, Add);
                }
            }
        }

        string windowClass = GetWindowClassName(window);

        if (buttonNames.Count > 0)
        {
            _logger.LogWarning(
                "Revit dialog buttons: DialogHwnd={DialogHwnd}, Class={WindowClass}, Text={Text}",
                FormatHandle(window),
                windowClass,
                string.Join(" | ", buttonNames));
        }

        if (texts.Count > 0)
        {
            _logger.LogWarning(
                "Revit dialog text: DialogHwnd={DialogHwnd}, Class={WindowClass}, Text={Text}",
                FormatHandle(window),
                windowClass,
                string.Join(" | ", texts));
        }
        else
        {
            _logger.LogWarning(
                "Revit dialog text unavailable: DialogHwnd={DialogHwnd}, Class={WindowClass}",
                FormatHandle(window),
                windowClass);
        }

        if (state.DialogEvent?.Message is { } message && !string.IsNullOrWhiteSpace(message))
        {
            _logger.LogWarning(
                "Queued Revit event (window association unverified): DialogHwnd={DialogHwnd}, Message={Message}",
                FormatHandle(window),
                message);
        }

        state.BodyLogged = true;
    }

    private static void WalkAccessible(IAccessible acc, int depth, Action<string?, bool> add)
    {
        if (depth > MaxAccessibleDepth)
        {
            return;
        }

        AppendAccessibleStrings(acc, ChildIdSelf, add);

        object[] children = GetAccessibleChildren(acc);
        for (int i = 0; i < children.Length; i++)
        {
            object child = children[i];
            if (child is int childId)
            {
                AppendAccessibleStrings(acc, childId, add);
                continue;
            }

            if (child is IAccessible nested)
            {
                WalkAccessible(nested, depth + 1, add);
            }
        }
    }

    private static void AppendAccessibleStrings(IAccessible acc, object childId, Action<string?, bool> add)
    {
        string? name = TryAcc(() => acc.accName(childId));
        add(name, IsPushButton(TryAcc(() => acc.accRole(childId))));
        if (!string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        add(TryAcc(() => acc.accValue(childId)), false);
        add(TryAcc(() => acc.accDescription(childId)), false);
    }

    private static object[] GetAccessibleChildren(IAccessible acc)
    {
        int n = 0;
        try
        {
            int count = acc.accChildCount;
            if (count <= 0)
            {
                return [];
            }

            n = count < MaxAccessibleChildren ? count : MaxAccessibleChildren;
            object[] buffer = new object[n];
            int hr = AccessibleChildren(acc, 0, n, buffer, out int obtained);
            if ((hr is 0 or 1) && obtained > 0)
            {
                if (obtained < n)
                {
                    Array.Resize(ref buffer, obtained);
                }

                return buffer;
            }
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            if (n <= 0)
            {
                return [];
            }
        }

        if (n <= 0)
        {
            return [];
        }

        object[] children = new object[n];
        for (int i = 0; i < n; i++)
        {
            children[i] = TryAcc(() => acc.accChild(i + 1)) ?? (i + 1);
        }

        return children;
    }

    private static IAccessible? TryGetAccessible(IntPtr hwnd)
    {
        try
        {
            Guid iid = typeof(IAccessible).GUID;
            int hr = AccessibleObjectFromWindow(hwnd, ObjIdClient, ref iid, out object? obj);
            return hr == 0 ? obj as IAccessible : null;
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return null;
        }
    }

    private static T? TryAcc<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return default;
        }
    }

    private static bool IsPushButton(object? role) => role switch
    {
        int value => value == RoleSystemPushButton,
        short value => value == RoleSystemPushButton,
        long value => value == RoleSystemPushButton,
        _ => false,
    };

    private static bool IsAccessibilityFailure(Exception ex) => ex is COMException or InvalidCastException;

    private static IEnumerable<IntPtr> FindDialogWindows(int processId)
    {
        foreach (IntPtr window in FindChildWindows(IntPtr.Zero, DialogClassName))
        {
            _ = NativeMethods.GetWindowThreadProcessId(window, out uint windowProcessId);
            if (windowProcessId == processId && NativeMethods.IsWindowEnabled(window) && NativeMethods.IsWindowVisible(window))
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
                NativeMethods.GetDlgCtrlID(handle),
                GetWindowText(handle),
                NativeMethods.IsWindowEnabled(handle),
                NativeMethods.IsWindowVisible(handle));
        }
    }

    private static IEnumerable<IntPtr> FindChildWindows(IntPtr parent, string className)
    {
        IntPtr child = IntPtr.Zero;
        while ((child = NativeMethods.FindWindowEx(parent, child, className, null)) != IntPtr.Zero)
        {
            yield return child;
        }
    }

    private static int? GetDefaultControlId(IntPtr dialog)
    {
        long result = NativeMethods.SendMessage(dialog, DmGetDefId, IntPtr.Zero, IntPtr.Zero).ToInt64();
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
        _ = NativeMethods.GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    private static string GetMessageText(IntPtr window)
    {
        int length = NativeMethods.SendMessage(window, WmGetTextLength, IntPtr.Zero, IntPtr.Zero).ToInt32();
        if (length <= 0)
        {
            return string.Empty;
        }

        int capacity = length + 1 < TextBufferSize ? length + 1 : TextBufferSize;
        var text = new StringBuilder(capacity);
        _ = NativeMethods.SendMessage(window, WmGetText, (IntPtr)capacity, text);
        return text.ToString();
    }

    private static string GetWindowClassName(IntPtr window)
    {
        var text = new StringBuilder(256);
        _ = NativeMethods.GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    private static string FormatHandle(IntPtr handle) => $"0x{handle.ToInt64():X}";

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(
        IntPtr hwnd,
        uint dwId,
        ref Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object? ppvObject);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(
        IAccessible paccContainer,
        int iChildStart,
        int cChildren,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] object[] rgvarChildren,
        out int pcObtained);

    [ComImport]
    [Guid("618736e0-3c3d-11cf-810c-00aa00389b71")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IAccessible
    {
        [DispId(-5001)]
        public int accChildCount { get; }

        [DispId(-5002)]
        public object accChild([In] object varChild);

        [DispId(-5003)]
        public string? accName([In] object varChild);

        [DispId(-5004)]
        public string? accValue([In] object varChild);

        [DispId(-5005)]
        public string? accDescription([In] object varChild);

        [DispId(-5006)]
        public object? accRole([In] object varChild);
    }

    private sealed class DialogWindowState(DateTime detectedAtUtc, DialogEventInfo? dialogEvent, string title)
    {
        public DateTime DetectedAtUtc { get; } = detectedAtUtc;
        public DialogEventInfo? DialogEvent { get; } = dialogEvent;
        public string Title { get; } = title;
        public bool AutoClickAttempted { get; set; }
        public bool BodyLogged { get; set; }
    }

    private sealed record DialogEventInfo(string DialogId, string Kind, string Message, string? DialogType, int? PreferredControlId);
}
