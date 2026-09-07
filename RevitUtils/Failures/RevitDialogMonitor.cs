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
    private const uint ObjIdWindow = 0;

    // "Обновление модели" (сообщение о версии центральной модели): единственная кнопка
    // "Отменить обновление" всегда задизейблена, кликать нечего — оставляем диалог как есть.
    private static readonly string[] ExcludedDialogTitles = ["Обновление модели"];

    private static readonly string[] KnownButtonTexts =
    [
        "OK",
        "Закрыть",
        "Продолжить",
        "Открыть",
        "Всегда загружать",
        "Игнорировать и продолжить открытие проекта",
        "Удалить размер(ы)",
        "Нет",
        "Не сохранять проект",
        "Освободить все элементы и рабочие наборы",
        "Освободить элементы и рабочие наборы",
        "Освободить неизмененные элементы и рабочие наборы",
    ];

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
        DialogButtonInfo? button = SelectButton(buttons, state.DialogEvent?.PreferredControlId, defaultControlId);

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
        _ = SendMessage(button.Handle, BmClick, IntPtr.Zero, IntPtr.Zero);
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

            string normalized = NormalizeButtonText(trimmed);
            if (isPushButton || IsChoiceButtonLabel(normalized) || KnownButtonTexts.Contains(normalized, StringComparer.OrdinalIgnoreCase))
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
            string normalized = NormalizeButtonText(button.Text);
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
            bool isButton = string.Equals(className, ButtonClassName, StringComparison.Ordinal);
            Add(GetWindowText(hWnd), isButton);
            Add(GetMessageText(hWnd), isButton);
            if (string.Equals(className, DirectUiClassName, StringComparison.Ordinal))
            {
                accessibleHosts.Add(hWnd);
            }

            return true;
        };
        _ = EnumChildWindows(window, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        if (texts.Count == 0)
        {
            CollectAccessibleTexts(accessibleHosts, ObjIdClient, Add);
        }

        if (texts.Count == 0)
        {
            CollectAccessibleTexts(accessibleHosts, ObjIdWindow, Add);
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

        state.BodyLogged = true;
    }

    private static void CollectAccessibleTexts(IReadOnlyList<IntPtr> hosts, uint objId, Action<string?, bool> add)
    {
        for (int i = 0; i < hosts.Count; i++)
        {
            if (TryGetAccessible(hosts[i], objId, out IAccessible? acc) && acc is not null)
            {
                WalkAccessible(acc, depth: 0, add);
            }
        }
    }

    private static void WalkAccessible(IAccessible acc, int depth, Action<string?, bool> add)
    {
        if (depth > MaxAccessibleDepth)
        {
            return;
        }

        AppendAccessibleStrings(acc, ChildIdSelf, add);

        object[] children = GetAccessibleChildren(acc);
        int n = children.Length < MaxAccessibleChildren ? children.Length : MaxAccessibleChildren;
        for (int i = 0; i < n; i++)
        {
            object child = children[i];
            if (TryAsChildId(child, out object childId))
            {
                AppendAccessibleStrings(acc, childId, add);
                continue;
            }

            if (child is string text)
            {
                add(text, false);
                continue;
            }

            IAccessible? nested = TryAsAccessible(child);
            if (nested is not null)
            {
                WalkAccessible(nested, depth + 1, add);
            }
        }
    }

    private static void AppendAccessibleStrings(IAccessible acc, object childId, Action<string?, bool> add)
    {
        add(TryAccName(acc, childId), IsPushButton(TryAccRole(acc, childId)));
        add(TryAccValue(acc, childId), false);
        add(TryAccDescription(acc, childId), false);
    }

    private static object[] GetAccessibleChildren(IAccessible acc)
    {
        int count = TryAccChildCount(acc);
        if (count <= 0)
        {
            return [];
        }

        int n = count < MaxAccessibleChildren ? count : MaxAccessibleChildren;
        if (TryAccessibleChildren(acc, n, out object[] fromApi) && fromApi.Length > 0)
        {
            return fromApi;
        }

        var children = new object[n];
        for (int i = 0; i < n; i++)
        {
            children[i] = TryAccChild(acc, i + 1) ?? (i + 1);
        }

        return children;
    }

    private static bool TryGetAccessible(IntPtr hwnd, uint objId, out IAccessible? acc)
    {
        acc = null;
        try
        {
            Guid iid = typeof(IAccessible).GUID;
            int hr = AccessibleObjectFromWindow(hwnd, objId, ref iid, out object? obj);
            if (hr != 0 || obj is null)
            {
                return false;
            }

            acc = (IAccessible)obj;
            return true;
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return false;
        }
    }

    private static bool TryAccessibleChildren(IAccessible acc, int count, out object[] children)
    {
        children = [];
        var buffer = new object[count];
        try
        {
            int hr = AccessibleChildren(acc, 0, count, buffer, out int obtained);
            if ((hr is 0 or 1) && obtained > 0)
            {
                if (obtained < buffer.Length)
                {
                    Array.Resize(ref buffer, obtained);
                }

                children = buffer;
                return true;
            }
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
        }

        return false;
    }

    private static int TryAccChildCount(IAccessible acc)
    {
        try
        {
            return acc.accChildCount;
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return 0;
        }
    }

    private static object? TryAccChild(IAccessible acc, int childId)
    {
        try
        {
            return acc.accChild(childId);
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return null;
        }
    }

    private static string? TryAccName(IAccessible acc, object childId)
    {
        try
        {
            return acc.accName(childId);
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return null;
        }
    }

    private static string? TryAccValue(IAccessible acc, object childId)
    {
        try
        {
            return acc.accValue(childId);
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return null;
        }
    }

    private static string? TryAccDescription(IAccessible acc, object childId)
    {
        try
        {
            return acc.accDescription(childId);
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return null;
        }
    }

    private static object? TryAccRole(IAccessible acc, object childId)
    {
        try
        {
            return acc.accRole(childId);
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return null;
        }
    }

    private static IAccessible? TryAsAccessible(object child)
    {
        if (child is IAccessible acc)
        {
            return acc;
        }

        try
        {
            return (IAccessible)child;
        }
        catch (Exception ex) when (IsAccessibilityFailure(ex))
        {
            return null;
        }
    }

    private static bool TryAsChildId(object child, out object childId)
    {
        switch (child)
        {
            case int value:
                childId = value;
                return true;
            case short value:
                childId = (int)value;
                return true;
            case long value when value is >= int.MinValue and <= int.MaxValue:
                childId = (int)value;
                return true;
            default:
                childId = ChildIdSelf;
                return false;
        }
    }

    private static bool IsPushButton(object? role) => role switch
    {
        int value => value == RoleSystemPushButton,
        short value => value == RoleSystemPushButton,
        long value => value == RoleSystemPushButton,
        _ => false,
    };

    // WHY: «Да»/Yes нельзя класть в KnownButtonTexts — SelectButton тогда предпочтёт Да вместо Нет.
    private static bool IsChoiceButtonLabel(string normalized) =>
        string.Equals(normalized, "Да", StringComparison.OrdinalIgnoreCase)
        || string.Equals(normalized, "Yes", StringComparison.OrdinalIgnoreCase)
        || string.Equals(normalized, "No", StringComparison.OrdinalIgnoreCase);

    // WHY: DirectUI часто возвращает DISP_E_MEMBERNOTFOUND на корневом accName — это «свойства нет», не сбой обхода.
    private static bool IsAccessibilityFailure(Exception ex) =>
        ex is COMException or InvalidCastException or NotImplementedException or UnauthorizedAccessException or ArgumentException;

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

    private static string GetMessageText(IntPtr window)
    {
        int length = SendMessage(window, WmGetTextLength, IntPtr.Zero, IntPtr.Zero).ToInt32();
        if (length <= 0)
        {
            return string.Empty;
        }

        int capacity = length + 1 < TextBufferSize ? length + 1 : TextBufferSize;
        var text = new StringBuilder(capacity);
        _ = SendMessage(window, WmGetText, (IntPtr)capacity, text);
        return text.ToString();
    }

    private static string GetWindowClassName(IntPtr window)
    {
        var text = new StringBuilder(256);
        _ = GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    private static string FormatHandle(IntPtr handle) => $"0x{handle.ToInt64():X}";

    private delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string? windowName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetDlgCtrlID(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, StringBuilder lParam);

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

internal sealed record DialogButtonInfo(IntPtr Handle, int ControlId, string Text, bool IsEnabled, bool IsVisible);
