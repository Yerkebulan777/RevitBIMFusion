using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClashWorksModule.Ui;

/// <summary>
/// The clash review window's view: the layout, the grid's sorting and grouping, and the progress timer.
/// Its state and rules live in <see cref="ClashReviewViewModel"/>, its Revit calls in <see cref="ClashReviewHost"/>.
/// The command shows one window modelessly, so Revit keeps running its external events; a repeated command activates
/// the open window, and closing it disposes the host and the view model.
/// </summary>
public sealed partial class ClashReviewWindow : Window
{
    private const string ListLevelPath = $"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.Level)}";
    private static readonly string[] _groupSortPaths =
    [
        $"{ListLevelPath}.{nameof(ClashListLevel.Elevation)}",
        $"{ListLevelPath}.{nameof(ClashListLevel.Label)}",
        $"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.GroupSortName)}",
    ];
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashReviewWindow>();

    // One review window: two would fight over the single review 3D view and its session, so the command activates the one already open.
    private static ClashReviewWindow? _open;

    private readonly ClashReviewHost _host;
    private readonly ClashReviewViewModel _viewModel;

    // Reads the queue again while the progress bar is shown: a handler may end without reporting to the window.
    private readonly DispatcherTimer _progressTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };

    public ClashReviewWindow(UIApplication application)
    {
        InitializeComponent();
        _host = new ClashReviewHost(application, _logger);
        _viewModel = new ClashReviewViewModel(_host, ClashOpeningSettings.Load(), _logger);
        _viewModel.IssuesRefreshRequested += RefreshIssueView;
        _viewModel.ProjectIssuesChanged += ShowProjectIssues;
        _viewModel.PreviewChanged += ShowPreview;
        _viewModel.DeselectRequested += DeselectIssues;
        _viewModel.SelectIssueRequested += SelectIssue;
        _viewModel.VisibleIssueSource = () => Issues.Items.OfType<ClashIssue>();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _progressTimer.Tick += (_, _) => _viewModel.UpdateProgress();
        DataContext = _viewModel;
        _open = this;
    }

    /// <summary>Activates the window that is already open; false when there is none.</summary>
    public static bool ActivateExisting()
    {
        if (_open is not { } window)
        {
            return false;
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
        return true;
    }

    /// <summary>Closes the open window while the application still runs, before Revit tears it down with its own windows.</summary>
    public static void CloseOpenWindow() => _open?.Close();

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _open = null;
        _progressTimer.Stop();
        _viewModel.Close();
        _host.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ClashReviewViewModel.ProgressActive))
        {
            // The marquee and the timer run only while the progress bar is shown.
            _progressTimer.IsEnabled = _viewModel.ProgressActive;
        }
    }

    // The handler alternates element/clash-zone zoom on repeated requests for the same clash.
    private void FocusIssue(object sender, RoutedEventArgs args) => _viewModel.FocusCommand.Execute(null);

    // The grid is the only way to open a clash, so Enter must work for keyboard and screen-reader users.
    private void FocusIssueOnEnter(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Return)
        {
            return;
        }

        args.Handled = true;
        _viewModel.FocusCommand.Execute(null);
    }

    private void OnIssueSelectionChanged(object sender, SelectionChangedEventArgs args) =>
        _viewModel.SetSelection(Issues.SelectedItems.OfType<ClashIssue>().ToArray(), Issues.SelectedItem as ClashIssue);

    private void OnSettingsLostFocus(object sender, RoutedEventArgs args) => _viewModel.CommitSettingsCommand.Execute(null);

    private void OnSettingsKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Return)
        {
            return;
        }

        args.Handled = true;
        _viewModel.CommitSettingsCommand.Execute(null);
    }

    // The grid's source is the report's issues; its filter keeps the rows that the status checkboxes allow.
    private void ShowProjectIssues() =>
        Issues.ItemsSource = new ListCollectionView(_viewModel.ProjectIssues) { Filter = item => item is ClashIssue issue && _viewModel.IsListed(issue) };

    private void RefreshIssueView()
    {
        if (Issues.ItemsSource is not ListCollectionView view)
        {
            return;
        }

        if (_viewModel.HasListPlacement && view.GroupDescriptions.Count == 0)
        {
            GroupIssues(view);
        }
        else
        {
            view.Refresh();
        }
    }

    private void DeselectIssues(ClashIssue[] blocked)
    {
        foreach (ClashIssue issue in blocked)
        {
            Issues.SelectedItems.Remove(issue);
        }
    }

    private void SelectIssue(ClashIssue issue)
    {
        Issues.SelectedItem = issue;
        Issues.ScrollIntoView(issue);
    }

    private void ShowPreview(string? path) => Preview.Source = path is null ? null : LoadPreview(path);

    // Decoding at thumbnail size (and closing the file) keeps selection changes cheap for large report images.
    private static BitmapImage? LoadPreview(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 220;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or FormatException or ArgumentException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not load clash preview {Path}", path);
            return null;
        }
    }

    private static void GroupIssues(ListCollectionView view)
    {
        using (view.DeferRefresh())
        {
            // Preorder rows so WPF can append groups while refreshing the view.
            view.IsDataInGroupOrder = true;
            for (int index = 0; index < _groupSortPaths.Length; index++)
            {
                view.SortDescriptions.Insert(index, new SortDescription(_groupSortPaths[index], ListSortDirection.Ascending));
            }
            view.SortDescriptions.Add(new SortDescription(nameof(ClashIssue.ListOrder), ListSortDirection.Ascending));
            view.GroupDescriptions.Add(new PropertyGroupDescription(ListLevelPath));
            view.GroupDescriptions.Add(new PropertyGroupDescription($"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.GroupName)}")
            {
                StringComparison = StringComparison.OrdinalIgnoreCase,
            });
        }
    }

    private void SortIssues(object sender, DataGridSortingEventArgs args)
    {
        if (Issues.ItemsSource is not ListCollectionView view || string.IsNullOrEmpty(args.Column.SortMemberPath))
        {
            return;
        }

        args.Handled = true;
        string property = args.Column.SortMemberPath;
        var direction = args.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        bool addToSort = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        bool grouped = view.GroupDescriptions.Count > 0;
        int firstColumnSort = grouped ? _groupSortPaths.Length : 0;
        using (view.DeferRefresh())
        {
            var sorts = view.SortDescriptions;
            int endColumnSort = grouped ? sorts.Count - 1 : sorts.Count;
            if (!addToSort)
            {
                while (endColumnSort > firstColumnSort)
                {
                    sorts.RemoveAt(--endColumnSort);
                }
            }

            int index = firstColumnSort;
            while (index < endColumnSort && sorts[index].PropertyName != property)
            {
                index++;
            }
            var columnSort = new SortDescription(property, direction);
            if (index == endColumnSort)
            {
                sorts.Insert(index, columnSort);
            }
            else
            {
                sorts[index] = columnSort;
            }
        }
        args.Column.SortDirection = direction;
    }
}
