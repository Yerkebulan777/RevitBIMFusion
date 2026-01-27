using System;
using System.Windows;

namespace RespectUI.Services;

/// <summary>
///     Provides a service for displaying windows and dialogs with proper ownership.
/// </summary>
public interface IWindowService
{
    /// <summary>
    ///     Shows a modal dialog window.
    /// </summary>
    /// <typeparam name="TView">The type of the window to show.</typeparam>
    /// <param name="configure">An optional action to configure the window (e.g., setting up its ViewModel) before it is shown.</param>
    /// <returns>A nullable boolean that indicates how the dialog was closed.</returns>
    bool? ShowDialog<TView>(Action<TView>? configure = null) where TView : Window;

    /// <summary>
    ///     Shows a non-modal window.
    /// </summary>
    /// <typeparam name="TView">The type of the window to show.</typeparam>
    /// <param name="configure">An optional action to configure the window (e.g., setting up its ViewModel) before it is shown.</param>
    void Show<TView>(Action<TView>? configure = null) where TView : Window;
}
