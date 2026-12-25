using ClashWorksModule.Core;
using System.Windows.Input;

namespace ClashWorksModule.Ui;

internal sealed class ClashWallGroupRow(
    ClashGroupKey key,
    ClashWallGroup group,
    int? clashCount,
    string[]? sampleComments,
    Action<ClashWallGroupRow, ClashWallGroup> onGroupChanged) : ObservableObject
{
    private ClashWallGroup _group = group;

    public ClashGroupKey Key { get; } = key;
    public ClashHostKind HostKind => Key.Kind;
    public string HostKindLabel => HostKind == ClashHostKind.Floor ? "Перекрытие" : "Стена";
    public string Prefix => Key.Prefix;
    public string ElementTypeText => Key.ElementType.Length == 0 ? "Без типа из связи" : Key.ElementType;
    public string DisplayPrefix => string.IsNullOrEmpty(Prefix) ? "(без префикса)" : Prefix;
    public bool IsInModel { get; } = sampleComments is not null;
    public string ClashCountText { get; } = clashCount?.ToString() ?? "–";
    public string SampleCommentsText { get; } = sampleComments switch
    {
        null => "Сохранённое правило",
        [] => "Марка пустая или начинается не с буквы",
        _ => string.Join(", ", sampleComments),
    };

    public ClashWallGroup Group => _group;

    /// <summary>Shows the group the rules give this row, without editing them.</summary>
    public void Show(ClashWallGroup next)
    {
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
    }

    public bool IsCut => _group == ClashWallGroup.Cut;
    public bool IsSkip => _group == ClashWallGroup.Skip;
    public bool IsManual => _group == ClashWallGroup.Manual;
    public bool IsNeedsAttention => IsInModel && _group == ClashWallGroup.Manual;

    public ICommand SetCutCommand => field ??= new RelayCommand(() => onGroupChanged(this, ClashWallGroup.Cut));
    public ICommand SetSkipCommand => field ??= new RelayCommand(() => onGroupChanged(this, ClashWallGroup.Skip));
    public ICommand SetManualCommand => field ??= new RelayCommand(() => onGroupChanged(this, ClashWallGroup.Manual));
}

internal sealed class ClashWallGroupsViewModel : ObservableObject
{
    private readonly Action _onRefreshFromModel;
    private readonly RelayCommand _saveCommand;
    private readonly RelayCommand _cancelCommand;
    private readonly HashSet<ClashGroupKey> _editedKeys = new();

    private ClashWallGroupSettings _savedSettings;
    private ClashWallGroupSettings _settings;
    private ClashWallScanSnapshot? _snapshot;
    private IReadOnlyDictionary<ClashGroupKey, int>? _clashCounts;
    private bool _isScanning;
    private bool _hasUnsavedChanges;
    private string _summaryText = "";
    private ClashWallGroupRow? _selectedRow;

    public ClashWallGroupsViewModel(
        ClashWallGroupSettings initialSettings,
        ClashWallScanSnapshot? initialSnapshot,
        IReadOnlyDictionary<ClashGroupKey, int>? clashCounts,
        Action onRefreshFromModel,
        Action<ClashWallGroupSettings> onSave,
        Action onCancel)
    {
        _savedSettings = initialSettings;
        _settings = initialSettings;
        _snapshot = initialSnapshot;
        _clashCounts = clashCounts;
        _onRefreshFromModel = onRefreshFromModel;
        RefreshFromModelCommand = new RelayCommand(RefreshFromModel, () => !_isScanning && _clashCounts is not null);
        _saveCommand = new RelayCommand(() => onSave(_settings), () => _hasUnsavedChanges);
        _cancelCommand = new RelayCommand(onCancel, () => _hasUnsavedChanges);
        SaveCommand = _saveCommand;
        CancelCommand = _cancelCommand;

        RebuildRows();
        UpdateSummary();
    }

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

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => Set(ref _hasUnsavedChanges, value);
    }

    public RelayCommand RefreshFromModelCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public void UpdateFromScan(
        ClashWallScanSnapshot? snapshot,
        IReadOnlyDictionary<ClashGroupKey, int>? clashCounts,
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

    internal void AcceptSaved()
    {
        _savedSettings = _settings;
        _editedKeys.Clear();
        SetUnsavedChanges(false);
        UpdateSummary();
    }

    internal void Revert()
    {
        _settings = _savedSettings;
        _editedKeys.Clear();
        SetUnsavedChanges(false);
        RebuildRows();
        UpdateSummary();
    }

    private void SetUnsavedChanges(bool value)
    {
        if (HasUnsavedChanges == value)
        {
            return;
        }

        HasUnsavedChanges = value;
        _saveCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();
    }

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
        ClashWallGroupSettings updated = _settings.WithGroup(row.Key, group);
        if (ReferenceEquals(updated, _settings))
        {
            return;
        }

        _editedKeys.Add(row.Key);
        _settings = updated;
        SetUnsavedChanges(true);
        row.Show(_settings.Classify(row.Key));
        UpdateSummary();
    }

    // Keep saved rows visible even when their unsaved group changes to Manual.
    private IEnumerable<ClashGroupKey> SavedKeys()
    {
        foreach (ClashGroupKey key in _savedSettings.ElementTypeKeys)
        {
            yield return key;
        }
        foreach (string prefix in _savedSettings.CutPrefixes.Concat(_savedSettings.SkipPrefixes))
        {
            yield return new(ClashHostKind.Wall, prefix);
        }
        foreach (string prefix in _savedSettings.FloorCutPrefixes.Concat(_savedSettings.FloorSkipPrefixes))
        {
            yield return new(ClashHostKind.Floor, prefix);
        }
        if (_savedSettings.EmptyPrefixGroup != ClashWallGroup.Manual)
        {
            yield return new(ClashHostKind.Wall, "");
        }
        if (_savedSettings.FloorEmptyPrefixGroup != ClashWallGroup.Manual)
        {
            yield return new(ClashHostKind.Floor, "");
        }
    }

    private void RebuildRows()
    {
        ClashGroupKey? selectedKey = _selectedRow?.Key;
        var statsByKey = _snapshot?.Prefixes.ToDictionary(stats => new ClashGroupKey(stats.HostKind, stats.Prefix)) ?? [];
        IEnumerable<ClashGroupKey> keys = _clashCounts?.Keys ?? SavedKeys().Union(_editedKeys).Union(statsByKey.Keys);

        var rowsByPrefix = keys
            .Select(CreateRow)
            .GroupBy(row => PrefixKey(row.Key));

        var sortedPrefixes = rowsByPrefix
            .OrderBy(rows => rows.Min(GetSortBucket))
            .ThenBy(rows => rows.Key.Kind)
            .ThenBy(rows => rows.Key.Prefix.Length == 0 ? 1 : 0)
            .ThenBy(rows => rows.Key.Prefix, StringComparer.Ordinal);

        Rows = sortedPrefixes
            .SelectMany(rows => rows.OrderBy(row => row.Key.ElementType, StringComparer.CurrentCultureIgnoreCase))
            .ToList();

        static ClashGroupKey PrefixKey(ClashGroupKey key) => key with { ElementType = "" };

        ClashWallGroupRow CreateRow(ClashGroupKey key)
        {
            statsByKey.TryGetValue(PrefixKey(key), out ClashWallPrefixStats? stats);
            int? count = _clashCounts is null ? null : _clashCounts.TryGetValue(key, out int found) ? found : 0;
            return new ClashWallGroupRow(key, _settings.Classify(key), count, stats?.SampleComments, OnRowGroupChanged);
        }

        RaiseChanged(nameof(Rows));

        SelectedRow = Rows.FirstOrDefault(row => row.Key == selectedKey);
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
            SummaryText = "Отчёта для модели нет. Показаны сохранённые правила.";
            return;
        }
        if (_snapshot is null)
        {
            SummaryText = "Нажмите «Обновить из модели».";
            return;
        }

        string model = string.IsNullOrWhiteSpace(_snapshot.ModelName) ? "Активная модель" : _snapshot.ModelName;
        var (cut, skip, manual) = _settings.CountGroups(_clashCounts);
        SummaryText = $"{model} · Коллизии: Авто — {cut} · Пропустить — {skip} · Вручную — {manual}";
    }
}
