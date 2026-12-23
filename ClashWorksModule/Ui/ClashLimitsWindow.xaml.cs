using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClashWorksModule.Ui;

/// <summary>The limits of a fix, edited beside the review: it shares the review window's view model, so a change recalculates the selected clash.</summary>
public sealed partial class ClashLimitsWindow : Window
{
    private readonly ClashReviewViewModel _viewModel;

    // Applies a value once typing pauses: applied only on leaving the window, it would grey the fix button under the click.
    private readonly DispatcherTimer _typingPause = new() { Interval = TimeSpan.FromMilliseconds(700) };

    internal ClashLimitsWindow(ClashReviewViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        _typingPause.Tick += (_, _) => Commit();
    }

    // A text box keeps its logical focus when the user clicks another window, so LostFocus alone would miss the value.
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Commit();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        _typingPause.Stop();
        _viewModel.CommitOrRestoreSettings();
    }

    private void OnLimitLostFocus(object sender, RoutedEventArgs args) => Commit();

    private void OnLimitTextChanged(object sender, TextChangedEventArgs args)
    {
        _typingPause.Stop();
        // Only the user's typing: not the values the window is filled with.
        if (((TextBox)sender).IsKeyboardFocused)
        {
            _typingPause.Start();
        }
    }

    private void OnLimitKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Return)
        {
            return;
        }

        args.Handled = true;
        Commit();
    }

    private void Commit()
    {
        _typingPause.Stop();
        _viewModel.CommitSettingsCommand.Execute(null);
    }
}
