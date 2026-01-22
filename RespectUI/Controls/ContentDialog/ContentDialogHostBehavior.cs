// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/ContentDialogHostBehavior.cs
// Copied to Framework project: 2026-01-20

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace RespectUI.Controls;

/// <summary>
/// Provides attached behavior helpers for dialog hosts implemented with <see cref="ContentPresenter"/>.
///
/// Exposes attached properties to enable the behavior on any <see cref="ContentPresenter"/>,
/// which will manage a <see cref="ContentDialogHostController"/> for runtime dialog lifecycle handling:
/// - monitor <see cref="ContentControl.ContentProperty"/> changes
/// - invoke controller callbacks when a dialog is added/removed
/// - propagate the <see cref="IsDisableSiblingsEnabledProperty"/> setting to the controller
///
/// Typical usage: attach `ContentDialogHostBehavior.IsEnabled="True"` to a <see cref="ContentPresenter"/>
/// placed in the window to enable dialog isolation behavior for dialogs injected into that presenter.
/// </summary>
public static class ContentDialogHostBehavior
{
    private static readonly DependencyPropertyDescriptor ContentPropertyDescriptor =
        DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl))!;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(ContentDialogHostBehavior),
        new PropertyMetadata(false, OnIsEnabledChanged)
    );

    public static readonly DependencyProperty IsDisableSiblingsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsDisableSiblingsEnabled",
            typeof(bool),
            typeof(ContentDialogHostBehavior),
            new PropertyMetadata(false, OnIsDisableSiblingsEnabledChanged)
        );

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State",
        typeof(BehaviorState),
        typeof(ContentDialogHostBehavior),
        new PropertyMetadata(null)
    );

    public static void SetIsEnabled(ContentPresenter element, bool value)
    {
        element.SetValue(IsEnabledProperty, value);
    }

    [AttachedPropertyBrowsableForType(typeof(ContentPresenter))]
    public static bool GetIsEnabled(ContentPresenter element)
    {
        return (bool)element.GetValue(IsEnabledProperty);
    }

    public static void SetIsDisableSiblingsEnabled(ContentPresenter element, bool value)
    {
        element.SetValue(IsDisableSiblingsEnabledProperty, value);
    }

    [AttachedPropertyBrowsableForType(typeof(ContentPresenter))]
    public static bool GetIsDisableSiblingsEnabled(ContentPresenter element)
    {
        return (bool)element.GetValue(IsDisableSiblingsEnabledProperty);
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContentPresenter presenter)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            var state = (BehaviorState?)presenter.GetValue(StateProperty);
            if (state == null)
            {
                state = new BehaviorState(presenter);
                presenter.SetValue(StateProperty, state);
            }

            state.Start();
            return;
        }

        if (presenter.GetValue(StateProperty) is BehaviorState existing)
        {
            existing.Stop();
            presenter.ClearValue(StateProperty);
        }
    }

    private static void OnIsDisableSiblingsEnabledChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e
    )
    {
        if (d is ContentPresenter presenter && presenter.GetValue(StateProperty) is BehaviorState state)
        {
            state.IsDisableSiblingsEnabled = (bool)e.NewValue;
        }
    }

    private sealed class BehaviorState
    {
        private readonly ContentPresenter _host;
        private readonly ContentDialogHostController _controller;
        private object? _currentContent;
        private bool _isStarted;

        public BehaviorState(ContentPresenter host)
        {
            _host = host;
            _controller = new ContentDialogHostController(host);
        }

        public bool IsDisableSiblingsEnabled
        {
            get => _controller.IsDisableSiblingsEnabled;
            set => _controller.IsDisableSiblingsEnabled = value;
        }

        public void Start()
        {
            if (_isStarted)
            {
                return;
            }

            _currentContent = _host.Content;
            IsDisableSiblingsEnabled = GetIsDisableSiblingsEnabled(_host);
            ContentPropertyDescriptor.AddValueChanged(_host, OnContentChanged);

            if (_currentContent != null)
            {
                _controller.HandleDialogAdded();
            }

            _isStarted = true;
        }

        public void Stop()
        {
            if (!_isStarted)
            {
                return;
            }

            ContentPropertyDescriptor.RemoveValueChanged(_host, OnContentChanged);

            if (_controller.IsDialogActive)
            {
                _controller.HandleDialogRemoved();
            }

            _isStarted = false;
        }

        private void OnContentChanged(object? sender, EventArgs e)
        {
            var newContent = _host.Content;
            var oldContent = _currentContent;

            if (oldContent == null && newContent != null)
            {
                _controller.HandleDialogAdded();
            }
            else if (oldContent != null && newContent == null)
            {
                _controller.HandleDialogRemoved();
            }

            _currentContent = newContent;
        }
    }
}

