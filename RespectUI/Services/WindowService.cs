using System;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Extensions.DependencyInjection;

namespace RespectUI.Services;

/// <inheritdoc/>
public class WindowService(IServiceProvider serviceProvider) : IWindowService
{
    /// <inheritdoc/>
    public bool? ShowDialog<TView>(Action<TView>? configure = null) where TView : Window
    {
        var window = serviceProvider.GetRequiredService<TView>();

        // Configure the window (e.g., its ViewModel) before showing.
        configure?.Invoke(window);

        // Set the owner to the main Revit window.
        // This MUST be done before showing the dialog.
        new WindowInteropHelper(window).Owner = Autodesk.Windows.ComponentManager.ApplicationWindow;

        return window.ShowDialog();
    }

    /// <inheritdoc/>
    public void Show<TView>(Action<TView>? configure = null) where TView : Window
    {
        var window = serviceProvider.GetRequiredService<TView>();

        // Configure the window (e.g., its ViewModel) before showing.
        configure?.Invoke(window);

        // Set the owner to the main Revit window.
        new WindowInteropHelper(window).Owner = Autodesk.Windows.ComponentManager.ApplicationWindow;

        window.Show();
    }
}
