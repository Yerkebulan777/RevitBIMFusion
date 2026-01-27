namespace RespectUI.Services;

/// <inheritdoc/>
public class WindowService(IServiceProvider serviceProvider) : IWindowService
{
    /// <inheritdoc/>
    public bool? ShowDialog<TView>(Action<TView>? configure = null) where TView : Window
    {
        var window = (TView?)serviceProvider.GetService(typeof(TView))
            ?? throw new InvalidOperationException($"Service '{typeof(TView).FullName}' is not registered.");

        // Configure the window (e.g., its ViewModel) before showing.
        configure?.Invoke(window);

        // Set the owner before showing the dialog.
        SetOwnerWindow(window);

        return window.ShowDialog();
    }

    /// <inheritdoc/>
    public void Show<TView>(Action<TView>? configure = null) where TView : Window
    {
        var window = (TView?)serviceProvider.GetService(typeof(TView))
            ?? throw new InvalidOperationException($"Service '{typeof(TView).FullName}' is not registered.");

        // Configure the window (e.g., its ViewModel) before showing.
        configure?.Invoke(window);

        // Set the owner before showing the window.
        SetOwnerWindow(window);

        window.Show();
    }

    private static void SetOwnerWindow(Window window)
    {
        if (window.Owner is not null)
        {
            return;
        }

        var owner = Application.Current?.MainWindow;
        if (owner is null || ReferenceEquals(owner, window))
        {
            return;
        }

        new WindowInteropHelper(window).Owner = new WindowInteropHelper(owner).Handle;
    }
}
