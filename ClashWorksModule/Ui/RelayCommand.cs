using System.Windows.Input;

namespace ClashWorksModule.Ui;

/// <summary>Runs an action for a button or key binding. <paramref name="canExecute"/> sets the button's enabled state.</summary>
internal sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => execute();

    /// <summary>Asks WPF to query <see cref="CanExecute"/> again after the state it reads has changed.</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
