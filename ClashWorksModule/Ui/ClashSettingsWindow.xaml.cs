using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClashWorksModule.Ui;

/// <summary>The review's shared settings window: parameters and thresholds share the review view model, construction groups use their own.</summary>
public sealed partial class ClashSettingsWindow : Window
{
    private readonly ClashReviewViewModel _viewModel;

    // Applies a value once typing pauses: applied only on leaving the window, it would grey the fix button under the click.
    private readonly DispatcherTimer _typingPause = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private bool _wallScanRequested;
    private bool _saved;

    internal ClashSettingsWindow(ClashReviewViewModel viewModel, ClashWallGroupsViewModel wallGroups)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        WallGroups = wallGroups;
        WallGroupsContent.DataContext = wallGroups;
        _typingPause.Tick += (_, _) => Commit();
    }

    internal ClashWallGroupsViewModel WallGroups { get; }

    // A text box keeps its logical focus when the user clicks another window, so LostFocus alone would miss the value.
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (!_saved)
        {
            Commit();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        _typingPause.Stop();
        if (!_saved)
        {
            _viewModel.CommitOrRestoreSettings();
        }
        else if (e.Cancel)
        {
            _saved = false;
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs args)
    {
        _typingPause.Stop();
        _saved = _viewModel.TrySaveSettings(WallGroups);
        if (_saved)
        {
            Close();
            return;
        }

        Tabs.SelectedItem = _viewModel.HasSettingsError || _viewModel.SettingsSaveFailed ? ParametersTab : WallGroupsTab;
    }

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        // DataGrid.SelectionChanged bubbles up to the TabControl.
        if (!ReferenceEquals(args.Source, Tabs))
        {
            return;
        }

        if (!ReferenceEquals(Tabs.SelectedItem, ParametersTab))
        {
            Commit();
        }
        if (ReferenceEquals(Tabs.SelectedItem, WallGroupsTab) && !_wallScanRequested)
        {
            _wallScanRequested = _viewModel.RequestWallScan();
        }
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
