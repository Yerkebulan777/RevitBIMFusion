using ClashWorksModule.Core;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace ClashWorksModule.Ui;

internal sealed class ClashWallGroupRow(
    ClashHostKind hostKind,
    string prefix,
    ClashWallGroup group,
    int? clashCount,
    string[]? sampleComments,
    Action<ClashWallGroupRow, ClashWallGroup> onGroupChanged) : INotifyPropertyChanged
{
    private ClashWallGroup _group = group;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ClashHostKind HostKind { get; } = hostKind;
    public string HostKindLabel => HostKind == ClashHostKind.Floor ? "Перекрытие" : "Стена";
    public string Prefix { get; } = prefix;
    public string DisplayPrefix => string.IsNullOrEmpty(Prefix) ? "(без префикса)" : Prefix;
    public bool IsEmptyPrefix => Prefix.Length == 0;
    public bool IsInModel { get; } = sampleComments is not null;
    public string ClashCountText { get; } = clashCount?.ToString() ?? "–";
    public string SampleCommentsText { get; } = sampleComments switch
    {
        null => "Сохранённое правило",
        [] => "Марка пустая или начинается не с буквы",
        _ => string.Join(", ", sampleComments),
    };

    public ClashWallGroup Group
    {
        get => _group;
        set
        {
            ClashWallGroup next = value is ClashWallGroup.Cut or ClashWallGroup.Skip or ClashWallGroup.Manual
                ? value
                : ClashWallGroup.Manual;
            if (_group == next)
            {
                return;
            }

            _group = next;
            RaiseChanged(nameof(Group));
            RaiseChanged(nameof(IsCut));
            RaiseChanged(nameof(IsSkip));
            RaiseChanged(nameof(IsManual));
            RaiseChanged(nameof(IsNeedsAttention));
            onGroupChanged(this, next);
        }
    }

    public bool IsCut => _group == ClashWallGroup.Cut;
    public bool IsSkip => _group == ClashWallGroup.Skip;
    public bool IsManual => _group == ClashWallGroup.Manual;
    public bool IsNeedsAttention => IsInModel && _group == ClashWallGroup.Manual;

    public ICommand SetCutCommand => field ??= new RelayCommand(() => Group = ClashWallGroup.Cut);
    public ICommand SetSkipCommand => field ??= new RelayCommand(() => Group = ClashWallGroup.Skip);
    public ICommand SetManualCommand => field ??= new RelayCommand(() => Group = ClashWallGroup.Manual);

    private void RaiseChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal sealed class ClashWallGroupsViewModel : INotifyPropertyChanged
{
    private readonly Action _onRefreshFromModel;
    private readonly ClashWallGroupSettings _initialSettings;
    private readonly HashSet<(ClashHostKind Kind, string Prefix)> _editedPrefixes = new();

    private ClashWallGroupSettings _settings;
    private ClashWallScanSnapshot? _snapshot;
    private IReadOnlyDictionary<(ClashHostKind Kind, string Prefix), int>? _clashCounts;
    private bool _isScanning;
    private string _summaryText = "";
    private ClashWallGroupRow? _selectedRow;

    public ClashWallGroupsViewModel(
        ClashWallGroupSettings initialSettings,
        ClashWallScanSnapshot? initialSnapshot,
        IReadOnlyDictionary<(ClashHostKind Kind, string Prefix), int>? clashCounts,
        Action onRefreshFromModel,
        Action<ClashWallGroupSettings> onSave,
        Action onCancel)
    {
        _initialSettings = initialSettings;
        _settings = initialSettings;
        _snapshot = initialSnapshot;
        _clashCounts = clashCounts;
        _onRefreshFromModel = onRefreshFromModel;
        RefreshFromModelCommand = new RelayCommand(RefreshFromModel, () => !_isScanning && _clashCounts is not null);
        SaveCommand = new RelayCommand(() => onSave(_settings));
        CancelCommand = new RelayCommand(onCancel);

        RebuildRows();
        UpdateSummary();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<ClashWallGroupRow> Rows { get; private set; } = [];

    public ClashWallGroupRow? SelectedRow
    {
        get => _selectedRow;
        set => Set(ref _selectedRow, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => Set(ref _summaryText, value);
    }

    public RelayCommand RefreshFromModelCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public void UpdateFromScan(
        ClashWallScanSnapshot? snapshot,
        IReadOnlyDictionary<(ClashHostKind Kind, string Prefix), int>? clashCounts,
        bool isScanning)
    {
        bool refreshWasEnabled = RefreshFromModelCommand.CanExecute(null);
        _isScanning = isScanning;
        if (!ReferenceEquals(_snapshot, snapshot) || !ReferenceEquals(_clashCounts, clashCounts))
        {
            _snapshot = snapshot;
            _clashCounts = clashCounts;
            RebuildRows();
        }
        if (refreshWasEnabled != RefreshFromModelCommand.CanExecute(null))
        {
            RefreshFromModelCommand.RaiseCanExecuteChanged();
        }
        UpdateSummary();
    }

    internal void ShowSaveError(string message) => SummaryText = message;

    private void RefreshFromModel()
    {
        if (!RefreshFromModelCommand.CanExecute(null))
        {
            return;
        }

        _isScanning = true;
        RefreshFromModelCommand.RaiseCanExecuteChanged();
        UpdateSummary();
        _onRefreshFromModel();
    }

    private void OnRowGroupChanged(ClashWallGroupRow row, ClashWallGroup group)
    {
        _editedPrefixes.Add((row.HostKind, row.Prefix));
        _settings = _settings.WithPrefixGroup(row.HostKind, row.Prefix, group);
        UpdateSummary();
    }

    // Keep saved rows visible even when their unsaved group changes to Manual.
    private IEnumerable<(ClashHostKind Kind, string Prefix)> SavedPrefixes()
    {
        foreach (string prefix in _initialSettings.CutPrefixes.Concat(_initialSettings.SkipPrefixes))
        {
            yield return (ClashHostKind.Wall, prefix);
        }
        foreach (string prefix in _initialSettings.FloorCutPrefixes.Concat(_initialSettings.FloorSkipPrefixes))
        {
            yield return (ClashHostKind.Floor, prefix);
        }
        if (_initialSettings.EmptyPrefixGroup != ClashWallGroup.Manual)
        {
            yield return (ClashHostKind.Wall, "");
        }
        if (_initialSettings.FloorEmptyPrefixGroup != ClashWallGroup.Manual)
        {
            yield return (ClashHostKind.Floor, "");
        }
    }

    private void RebuildRows()
    {
        (ClashHostKind Kind, string Prefix)? selectedKey = _selectedRow is null
            ? null
            : (_selectedRow.HostKind, _selectedRow.Prefix);
        var statsByKey = _snapshot?.Prefixes.ToDictionary(stats => (stats.HostKind, stats.Prefix)) ?? [];
        var items = new List<ClashWallGroupRow>(_clashCounts?.Count ?? statsByKey.Count);
        if (_clashCounts is not null)
        {
            foreach (var pair in _clashCounts)
            {
                if (pair.Value > 0)
                {
                    AddRow(pair.Key, pair.Value);
                }
            }
        }
        else
        {
            foreach (var key in SavedPrefixes().Union(_editedPrefixes).Union(statsByKey.Keys))
            {
                AddRow(key, null);
            }
        }

        void AddRow((ClashHostKind Kind, string Prefix) key, int? count)
        {
            statsByKey.TryGetValue(key, out ClashWallPrefixStats? stats);
            ClashWallGroup group = _settings.ClassifyPrefix(key.Kind, key.Prefix);
            items.Add(new ClashWallGroupRow(key.Kind, key.Prefix, group, count, stats?.SampleComments, OnRowGroupChanged));
        }

        Rows = items
            .OrderBy(GetSortBucket)
            .ThenBy(row => row.HostKind)
            .ThenBy(row => row.IsEmptyPrefix ? 1 : 0)
            .ThenBy(row => row.Prefix, StringComparer.Ordinal)
            .ToList();

        RaiseChanged(nameof(Rows));

        SelectedRow = selectedKey is not { } target
            ? null
            : Rows.FirstOrDefault(row => row.HostKind == target.Kind && string.Equals(row.Prefix, target.Prefix, StringComparison.Ordinal));
    }

    // In-model unassigned/new prefixes stay at the top so the user sees what still needs attention.
    private static int GetSortBucket(ClashWallGroupRow row) =>
        row.IsInModel
            ? (row.Group == ClashWallGroup.Manual ? 0 : 1)
            : 2;

    private void UpdateSummary()
    {
        if (_isScanning)
        {
            SummaryText = "Сканирование стен и перекрытий активной модели…";
            return;
        }
        if (_clashCounts is null)
        {
            SummaryText = "Для этой модели нет отчёта. Показаны сохранённые правила.";
            return;
        }
        if (_snapshot is null)
        {
            SummaryText = "Скан модели ещё не выполнен — нажмите «Обновить из модели».";
            return;
        }

        string model = string.IsNullOrWhiteSpace(_snapshot.ModelName) ? "Активная модель" : _snapshot.ModelName;
        var (cut, skip, manual) = _settings.CountGroups(_clashCounts);
        SummaryText = $"{model} · Коллизии: Вырезать — {cut} · Пропустить — {skip} · Вручную — {manual}";
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    private void RaiseChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
