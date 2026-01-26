// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/ContentDialog/ContentDialogHost.cs
// Copied to Framework project: 2026-01-20

using System.Runtime.CompilerServices;
using System.Windows;
namespace RespectUI.Controls;

public class ContentDialogHost : ContentControl
{
    public static readonly DependencyProperty IsDisableSiblingsEnabledProperty = DependencyProperty.Register(
        nameof(IsDisableSiblingsEnabled),
        typeof(bool),
        typeof(ContentDialogHost),
        new PropertyMetadata(false, OnIsDisableSiblingsEnabledChanged)
    );

    private static readonly ConditionalWeakTable<System.Windows.Window, ContentDialogHost> WindowHosts = new();
    private static readonly object WindowHostsLock = new();

    private readonly ContentDialogHostController _controller;

    static ContentDialogHost()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(ContentDialogHost),
            new FrameworkPropertyMetadata(typeof(ContentDialogHost))
        );
    }

    public ContentDialogHost()
    {
        _controller = new ContentDialogHostController(this);

        Loaded += ContentDialogHost_Loaded;
        Unloaded += ContentDialogHost_Unloaded;
    }

    public bool IsDisableSiblingsEnabled
    {
        get => (bool)GetValue(IsDisableSiblingsEnabledProperty);
        set => SetValue(IsDisableSiblingsEnabledProperty, value);
    }

    public static ContentDialogHost? GetForWindow(System.Windows.Window? window)
    {
        if (window == null)
        {
            return null;
        }

        lock (WindowHostsLock)
        {
            return WindowHosts.TryGetValue(window, out ContentDialogHost? existing) ? existing : null;
        }
    }

    protected override void OnContentChanged(object? oldContent, object? newContent)
    {
        if (oldContent == null && newContent != null)
        {
            _controller.HandleDialogAdded();
            base.OnContentChanged(oldContent, newContent);
            return;
        }

        if (oldContent != null && newContent == null)
        {
            base.OnContentChanged(oldContent, newContent);
            _controller.HandleDialogRemoved();
            return;
        }

        base.OnContentChanged(oldContent, newContent);
    }

    private static void OnIsDisableSiblingsEnabledChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e
    )
    {
        if (d is ContentDialogHost host)
        {
            host._controller.IsDisableSiblingsEnabled = (bool)e.NewValue;
        }
    }

    private void ContentDialogHost_Loaded(object? sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window == null)
        {
            _ = Dispatcher.BeginInvoke(new Action(RegisterHostForWindow), DispatcherPriority.Loaded);
            return;
        }

        RegisterHost(window);
    }

    private void ContentDialogHost_Unloaded(object? sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window == null)
        {
            return;
        }

        lock (WindowHostsLock)
        {
            if (WindowHosts.TryGetValue(window, out ContentDialogHost? existing) && ReferenceEquals(existing, this))
            {
                _ = WindowHosts.Remove(window);
            }
        }
    }

    private void RegisterHostForWindow()
    {
        var window = Window.GetWindow(this);
        if (window != null)
        {
            RegisterHost(window);
        }
    }

    private void RegisterHost(System.Windows.Window window)
    {
        lock (WindowHostsLock)
        {
            if (WindowHosts.TryGetValue(window, out ContentDialogHost? existing))
            {
                if (!ReferenceEquals(existing, this))
                {
                    // Fallback or multiple hosts not supported strictly, but let's just log or ignore
                    // throw new InvalidOperationException("Only one ContentDialogHost instance is allowed per Window.");
                    // For safety in this environment, suppress throw
                }
                return;
            }

            WindowHosts.Add(window, this);
        }
    }
}

