// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/ContentDialogHostController.cs
// Copied to Framework project: 2026-01-20

namespace RespectUI.Controls;

/// <summary>
/// Controller that manages the runtime behavior of a single <see cref="ContentDialogHost"/> instance.
/// </summary>
internal sealed class ContentDialogHostController
{
    private readonly DependencyObject _host;
    private readonly HashSet<DependencyObject> _disabledElements = [];
    private readonly Dictionary<InputBinding, InputBindingCommandState> _inputBindingCommandStates = [];

    private List<InputBinding>? _hostInputBindings;
    private List<CommandBinding>? _hostCommandBindings;

    private bool _hostWindowBlocked;
    private bool _siblingsIsDisabled;
    private IInputElement? _previousFocusedElement;

    public ContentDialogHostController(DependencyObject host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public bool IsDisableSiblingsEnabled
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;

            if (!IsDialogActive)
            {
                return;
            }

            if (field && !_siblingsIsDisabled)
            {
                DisableHostSiblings();
            }
            else if (!field && _siblingsIsDisabled)
            {
                RestoreDialogHostSiblings();
            }
        }
    }

    public bool IsDialogActive { get; private set; }

    public void HandleDialogAdded()
    {
        if (IsDialogActive)
        {
            return;
        }

        StorePreviousFocus();
        BlockHostWindowInput();

        if (IsDisableSiblingsEnabled && !_siblingsIsDisabled)
        {
            DisableHostSiblings();
        }

        IsDialogActive = true;
    }

    public void HandleDialogRemoved()
    {
        if (!IsDialogActive)
        {
            return;
        }

        if (_siblingsIsDisabled)
        {
            RestoreDialogHostSiblings();
        }

        UnblockHostWindowInput();
        RestorePreviousFocus();

        IsDialogActive = false;
    }

    private void StorePreviousFocus()
    {
        IInputElement? focused = Keyboard.FocusedElement;
        _previousFocusedElement = IsValidInputElement(focused) ? focused : null;
    }

    private void RestorePreviousFocus()
    {
        if (_previousFocusedElement != null && _host is DispatcherObject dispatcherObject)
        {
            _ = dispatcherObject.Dispatcher.BeginInvoke(
                () =>
                {
                    if (
                        dispatcherObject.Dispatcher
                            is { HasShutdownStarted: false, HasShutdownFinished: false }
                        && IsValidInputElement(_previousFocusedElement)
                    )
                    {
                        _ = _previousFocusedElement.Focus();
                    }

                    _previousFocusedElement = null;
                },
                DispatcherPriority.Input
            );
        }
    }

    private static bool IsValidInputElement(IInputElement? element)
    {
        return element is UIElement or ContentElement or UIElement3D;
    }

    private void DisableHostSiblings()
    {
        _disabledElements.Clear();

        DependencyObject? parent = GetParent(_host);
        if (parent == null)
        {
            return;
        }

        // Simplified disabled logic for Framework project
        if (parent is Panel panel)
        {
            foreach (UIElement child in panel.Children.OfType<UIElement>())
            {
                DisableNonHostElement(child);
            }
        }
        else if (parent is ContentControl contentControl && contentControl.Content is DependencyObject content)
        {
            DisableNonHostElement(content);
        }
        else
        {
            // Fallback to logical tree
            foreach (DependencyObject obj in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                DisableNonHostElement(obj);
            }
        }

        _siblingsIsDisabled = true;
    }

    private void RestoreDialogHostSiblings()
    {
        foreach (DependencyObject obj in _disabledElements)
        {
            switch (obj)
            {
                case UIElement ui:
                    ui.SetCurrentValue(UIElement.IsEnabledProperty, true);
                    break;

                case FrameworkContentElement fce:
                    fce.SetCurrentValue(ContentElement.IsEnabledProperty, true);
                    break;
            }
        }

        _disabledElements.Clear();
        _siblingsIsDisabled = false;
    }

    private void DisableNonHostElement(DependencyObject? d)
    {
        if (d == null)
        {
            return;
        }

        if (IsPartOfHost(d) || ReferenceEquals(d, _host))
        {
            return;
        }

        try
        {
            if (d is UIElement { IsEnabled: true } ui)
            {
                _ = _disabledElements.Add(d);
                ui.SetCurrentValue(UIElement.IsEnabledProperty, false);
            }
            else if (d is FrameworkContentElement { IsEnabled: true } fce)
            {
                _ = _disabledElements.Add(d);
                fce.SetCurrentValue(ContentElement.IsEnabledProperty, false);
            }
        }
        catch
        {
            // Ignore failure
        }
    }

    private void BlockHostWindowInput()
    {
        if (_hostWindowBlocked)
        {
            return;
        }

        if (Window.GetWindow(_host) is not { } window)
        {
            return;
        }

        AccessKeyManager.AddAccessKeyPressedHandler(window, HostAccessKeySuppressHandler);
        CommandManager.AddPreviewExecutedHandler(window, PreviewExecutedSuppressHandler);
        CommandManager.AddPreviewCanExecuteHandler(window, PreviewCanExecuteSuppressHandler);

        if (window.InputBindings.Count > 0 && _hostInputBindings == null)
        {
            _hostInputBindings = [.. window.InputBindings.Cast<InputBinding>()];
            _inputBindingCommandStates.Clear();

            foreach (InputBinding inputBinding in _hostInputBindings)
            {
                BindingBase? commandBinding = BindingOperations.GetBindingBase(
                    inputBinding,
                    InputBinding.CommandProperty
                );
                ICommand? commandValue = commandBinding == null ? inputBinding.Command : null;

                if (commandBinding != null)
                {
                    BindingOperations.ClearBinding(inputBinding, InputBinding.CommandProperty);
                }

                _inputBindingCommandStates[inputBinding] = new InputBindingCommandState(
                    commandBinding,
                    commandValue
                );
            }

            window.InputBindings.Clear();
        }

        if (window.CommandBindings.Count > 0 && _hostCommandBindings == null)
        {
            _hostCommandBindings = [.. window.CommandBindings.Cast<CommandBinding>()];
            window.CommandBindings.Clear();
        }

        _hostWindowBlocked = true;
    }

    private void UnblockHostWindowInput()
    {
        if (Window.GetWindow(_host) is not { } window)
        {
            _hostWindowBlocked = false;
            return;
        }

        AccessKeyManager.RemoveAccessKeyPressedHandler(window, HostAccessKeySuppressHandler);
        CommandManager.RemovePreviewExecutedHandler(window, PreviewExecutedSuppressHandler);
        CommandManager.RemovePreviewCanExecuteHandler(window, PreviewCanExecuteSuppressHandler);

        if (_hostInputBindings != null)
        {
            foreach (InputBinding ib in _hostInputBindings)
            {
                _ = window.InputBindings.Add(ib);

                if (_inputBindingCommandStates.TryGetValue(ib, out InputBindingCommandState state))
                {
                    if (state.CommandBinding != null)
                    {
                        BindingOperations.SetBinding(ib, InputBinding.CommandProperty, state.CommandBinding);
                    }
                    else if (state.CommandValue != null)
                    {
                        ib.Command = state.CommandValue;
                    }
                    else
                    {
                        ib.ClearValue(InputBinding.CommandProperty);
                    }
                }
            }

            _hostInputBindings = null;
            _inputBindingCommandStates.Clear();
        }

        if (_hostCommandBindings != null)
        {
            foreach (CommandBinding cb in _hostCommandBindings)
            {
                _ = window.CommandBindings.Add(cb);
            }

            _hostCommandBindings = null;
        }

        _hostWindowBlocked = false;
    }

    private bool IsPartOfHost(DependencyObject d)
    {
        DependencyObject? current = d;
        while (current != null)
        {
            if (ReferenceEquals(current, _host))
            {
                return true;
            }

            current = GetParent(current);
        }

        return false;
    }

    private void HostAccessKeySuppressHandler(object sender, AccessKeyPressedEventArgs e)
    {
        if (e.Target is not DependencyObject target)
        {
            return;
        }

        if (IsPartOfHost(target))
        {
            return;
        }

        e.Target = null;
    }

    private void PreviewExecutedSuppressHandler(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && !IsPartOfHost(d))
        {
            e.Handled = true;
        }
    }

    private void PreviewCanExecuteSuppressHandler(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && !IsPartOfHost(d))
        {
            e.CanExecute = false;
            e.Handled = true;
        }
    }

    private static DependencyObject? GetParent(DependencyObject d)
    {
        try
        {
            DependencyObject p = VisualTreeHelper.GetParent(d);
            if (p != null)
            {
                return p;
            }

            DependencyObject lp = LogicalTreeHelper.GetParent(d);
            if (lp != null)
            {
                return lp;
            }
        }
        catch
        {
            // ignored
        }

        return d is FrameworkElement fe ? fe.Parent ?? fe.TemplatedParent : null;
    }

    private readonly record struct InputBindingCommandState(
        BindingBase? CommandBinding,
        ICommand? CommandValue
    );
}

