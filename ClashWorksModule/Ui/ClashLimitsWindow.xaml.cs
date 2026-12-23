using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace ClashWorksModule.Ui;

/// <summary>The limits of a fix, edited beside the review: it shares the review window's view model, so a change recalculates the selected clash.</summary>
public sealed partial class ClashLimitsWindow : Window
{
    private readonly ClashReviewViewModel _viewModel;

    internal ClashLimitsWindow(ClashReviewViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
    }

    // A text box keeps its logical focus when the user clicks another window, so LostFocus alone would miss the value.
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        _viewModel.CommitSettingsCommand.Execute(null);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        _viewModel.CommitOrRestoreSettings();
    }

    private void OnLimitLostFocus(object sender, RoutedEventArgs args) => _viewModel.CommitSettingsCommand.Execute(null);

    private void OnLimitKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Return)
        {
            return;
        }

        args.Handled = true;
        _viewModel.CommitSettingsCommand.Execute(null);
    }
}
