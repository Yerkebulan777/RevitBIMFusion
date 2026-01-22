// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/ContentDialogHostController.cs
// Copied to Framework project: 2026-01-20

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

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
    private bool _dialogActive;

    private IInputElement? _previousFocusedElement;

    private bool _isDisableSiblingsEnabled;

    public ContentDialogHostController(DependencyObject host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public bool IsDisableSiblingsEnabled
    {
        get => _isDisableSiblingsEnabled;
        set
        {
            if (_isDisableSiblingsEnabled == value)
            {
                return;
            }

            _isDisableSiblingsEnabled = value;

            if (!_dialogActive)
            {
                return;
            }

            if (_isDisableSiblingsEnabled && !_siblingsIsDisabled)
            {
                DisableHostSiblings();
            }
            else if (!_isDisableSiblingsEnabled && _siblingsIsDisabled)
            {
                RestoreDialogHostSiblings();
            }
        }
    }

    public bool IsDialogActive => _dialogActive;

    public void HandleDialogAdded()
    {
        if (_dialogActive)
        {
            return;
        }

        StorePreviousFocus();
        BlockHostWindowInput();

        if (IsDisableSiblingsEnabled && !_siblingsIsDisabled)
        {
            DisableHostSiblings();
        }

        _dialogActive = true;
    }

    public void HandleDialogRemoved()
    {
        if (!_dialogActive)
        {
            return;
        }

        if (_siblingsIsDisabled)
        {
            RestoreDialogHostSiblings();
        }

        UnblockHostWindowInput();
        RestorePreviousFocus();

        _dialogActive = false;
    }

    private void StorePreviousFocus()
    {
        IInputElement? focused = Keyboard.FocusedElement;
        if (IsValidInputElement(focused))
        {
            _previousFocusedElement = focused;
        }
        else
        {
            _previousFocusedElement = null;
        }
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
                        _previousFocusedElement.Focus();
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

        var parent = GetParent(_host);
        if (parent == null)
        {
            return;
        }

        // Simplified disabled logic for Framework project
        if (parent is Panel panel)
        {
             foreach (var child in panel.Children.OfType<UIElement>())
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
             foreach (var obj in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
             {
                 DisableNonHostElement(obj);
             }
        }

        _siblingsIsDisabled = true;
    }

    private void RestoreDialogHostSiblings()
    {
        foreach (var obj in _disabledElements)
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
                _disabledElements.Add(d);
                ui.SetCurrentValue(UIElement.IsEnabledProperty, false);
            }
            else if (d is FrameworkContentElement { IsEnabled: true } fce)
            {
                _disabledElements.Add(d);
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

            foreach (var inputBinding in _hostInputBindings)
            {
                var commandBinding = BindingOperations.GetBindingBase(
                    inputBinding,
                    InputBinding.CommandProperty
                );
                var commandValue = commandBinding == null ? inputBinding.Command : null;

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
            foreach (var ib in _hostInputBindings)
            {
                window.InputBindings.Add(ib);

                if (_inputBindingCommandStates.TryGetValue(ib, out var state))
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
            foreach (var cb in _hostCommandBindings)
            {
                window.CommandBindings.Add(cb);
            }

            _hostCommandBindings = null;
        }

        _hostWindowBlocked = false;
    }

    private bool IsPartOfHost(DependencyObject d)
    {
        var current = d;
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
        var target = e.Target as DependencyObject;
        if (target is null)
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
            var p = VisualTreeHelper.GetParent(d);
            if (p != null)
            {
                return p;
            }

            var lp = LogicalTreeHelper.GetParent(d);
            if (lp != null)
            {
                return lp;
            }
        }
        catch
        {
            // ignored
        }

        if (d is FrameworkElement fe)
        {
            return fe.Parent ?? fe.TemplatedParent;
        }

        return null;
    }

    private readonly record struct InputBindingCommandState(
        BindingBase? CommandBinding,
        ICommand? CommandValue
    );
}

