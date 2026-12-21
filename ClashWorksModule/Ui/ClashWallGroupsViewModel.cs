using ClashWorksModule.Core;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace ClashWorksModule.Ui;

internal sealed class ClashWallGroupRow(
    string prefix,
    ClashWallGroup group,
    int wallCount,
    int clashCount,
    bool hasReport,
    string[] sampleComments,
    Action<ClashWallGroupRow, ClashWallGroup> onGroupChanged) : INotifyPropertyChanged
{
    private ClashWallGroup _group = group;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Prefix { get; } = prefix;
    public string DisplayPrefix => string.IsNullOrEmpty(Prefix) ? "(без префикса)" : Prefix;
    public bool IsEmptyPrefix => Prefix.Length == 0;
    public bool IsInModel => WallCount > 0;
    public int WallCount { get; } = wallCount;
    public int ClashCount { get; } = clashCount;
    public string ClashCountText => hasReport ? ClashCount.ToString() : "–";

    public string SampleCommentsText =>
        !IsInModel
            ? "Нет в текущей модели"
            : IsEmptyPrefix && sampleComments.Length == 0
                ? "Без комментария / не с буквы"
                : string.Join(", ", sampleComments);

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
    private readonly Action<ClashWallGroupSettings> _onSave;
    private readonly Action _onCancel;
    private readonly RelayCommand _refreshCommand;
    private readonly HashSet<string> _pinnedPrefixes = new(StringComparer.Ordinal);

    private ClashWallGroupSettings _settings;
    private ClashWallScanSnapshot? _snapshot;
    private IReadOnlyDictionary<string, int>? _clashCounts;
    private bool _isScanning;
    private string _summaryText = "";
    private string _newPrefixText = "";
    private string _addPrefixError = "";
    private ClashWallGroupRow? _selectedRow;

    public ClashWallGroupsViewModel(
        ClashWallGroupSettings initialSettings,
        ClashWallScanSnapshot? initialSnapshot,
        IReadOnlyDictionary<string, int>? clashCounts,
        Action onRefreshFromModel,
        Action<ClashWallGroupSettings> onSave,
        Action onCancel)
    {
        _settings = initialSettings;
        _pinnedPrefixes.UnionWith(_settings.CutPrefixes);
        _pinnedPrefixes.UnionWith(_settings.SkipPrefixes);
        _snapshot = initialSnapshot;
        _clashCounts = clashCounts;
        _onRefreshFromModel = onRefreshFromModel;
        _onSave = onSave;
        _onCancel = onCancel;

        Rows = new ObservableCollection<ClashWallGroupRow>();
        _refreshCommand = new RelayCommand(RefreshFromModel, () => !_isScanning);
        RefreshFromModelCommand = _refreshCommand;
        AddPrefixCommand = new RelayCommand(AddPrefix);
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(Cancel);

        RebuildRows();
        UpdateSummary();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ClashWallGroupRow> Rows { get; }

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

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value))
            {
                _refreshCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string NewPrefixText
    {
        get => _newPrefixText;
        set
        {
            if (Set(ref _newPrefixText, value) && _addPrefixError.Length > 0)
            {
                AddPrefixError = "";
            }
        }
    }

    public string AddPrefixError
    {
        get => _addPrefixError;
        private set
        {
            if (Set(ref _addPrefixError, value))
            {
                RaiseChanged(nameof(HasAddPrefixError));
            }
        }
    }

    public bool HasAddPrefixError => _addPrefixError.Length > 0;

    internal ClashWallGroupSettings WorkingSettings => _settings;

    public ICommand RefreshFromModelCommand { get; }
    public ICommand AddPrefixCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public void UpdateFromScan(
        ClashWallScanSnapshot? snapshot,
        IReadOnlyDictionary<string, int>? clashCounts,
        bool isScanning)
    {
        _snapshot = snapshot;
        _clashCounts = clashCounts;
        IsScanning = isScanning;
        RebuildRows();
        UpdateSummary();
    }

    private void RefreshFromModel()
    {
        IsScanning = true;
        UpdateSummary();
        _onRefreshFromModel();
    }

    private void AddPrefix()
    {
        string normalized = ClashWallPrefix.Extract(NewPrefixText);
        if (normalized.Length == 0)
        {
            AddPrefixError = "Введите буквы в начале префикса (например: СЖМ, CWV, CIV).";
            return;
        }

        AddPrefixError = "";
        NewPrefixText = "";

        ClashWallGroupRow? existing = Rows.FirstOrDefault(row => string.Equals(row.Prefix, normalized, StringComparison.Ordinal));
        if (existing is not null)
        {
            SelectedRow = existing;
            return;
        }

        _pinnedPrefixes.Add(normalized);
        RebuildRows();
        SelectedRow = Rows.FirstOrDefault(row => string.Equals(row.Prefix, normalized, StringComparison.Ordinal));
        UpdateSummary();
    }

    private void Save() => _onSave(_settings);

    private void Cancel() => _onCancel();

    private void OnRowGroupChanged(ClashWallGroupRow row, ClashWallGroup group)
    {
        _settings = _settings.WithPrefixGroup(row.Prefix, group);
        UpdateSummary();
    }

    private void RebuildRows()
    {
        string? selectedPrefix = _selectedRow?.Prefix;
        Dictionary<string, ClashWallPrefixStats> statsByPrefix =
            _snapshot?.Prefixes.ToDictionary(stats => stats.Prefix, StringComparer.Ordinal) ?? new(StringComparer.Ordinal);

        var allPrefixes = new HashSet<string>(statsByPrefix.Keys, StringComparer.Ordinal);
        allPrefixes.UnionWith(_settings.CutPrefixes);
        allPrefixes.UnionWith(_settings.SkipPrefixes);
        allPrefixes.UnionWith(_pinnedPrefixes);
        if (_settings.EmptyPrefixGroup != ClashWallGroup.Manual)
        {
            allPrefixes.Add("");
        }

        bool hasReport = _clashCounts is not null;
        var items = new List<ClashWallGroupRow>(allPrefixes.Count);
        foreach (string prefix in allPrefixes)
        {
            statsByPrefix.TryGetValue(prefix, out ClashWallPrefixStats? stats);
            int wallCount = stats?.WallCount ?? 0;
            string[] samples = stats?.SampleComments ?? [];
            int clashCount = 0;
            if (_clashCounts is not null)
            {
                _clashCounts.TryGetValue(prefix, out clashCount);
            }

            ClashWallGroup group = _settings.ClassifyPrefix(prefix);
            items.Add(new ClashWallGroupRow(prefix, group, wallCount, clashCount, hasReport, samples, OnRowGroupChanged));
        }

        List<ClashWallGroupRow> ordered = items
            .OrderBy(GetSortBucket)
            .ThenBy(row => row.IsEmptyPrefix ? 1 : 0)
            .ThenBy(row => row.Prefix, StringComparer.Ordinal)
            .ToList();

        Rows.Clear();
        foreach (ClashWallGroupRow row in ordered)
        {
            Rows.Add(row);
        }

        SelectedRow = selectedPrefix is null
            ? null
            : Rows.FirstOrDefault(row => string.Equals(row.Prefix, selectedPrefix, StringComparison.Ordinal));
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
            SummaryText = "Сканирование базовых стен активной модели…";
            return;
        }
        if (_snapshot is null)
        {
            SummaryText = "Скан модели ещё не выполнен — нажмите «Обновить из модели».";
            return;
        }

        string model = string.IsNullOrWhiteSpace(_snapshot.ModelName) ? "Активная модель" : _snapshot.ModelName;
        SummaryText = $"{model}: Вырезать — {FormatBucket(ClashWallGroup.Cut, includeLabel: true)}"
            + $" · Пропустить — {FormatBucket(ClashWallGroup.Skip, includeLabel: false)}"
            + $" · Вручную — {FormatBucket(ClashWallGroup.Manual, includeLabel: false)}";

        string FormatBucket(ClashWallGroup group, bool includeLabel)
        {
            List<ClashWallGroupRow> rows = Rows.Where(row => row.IsInModel && row.Group == group).ToList();
            string label = includeLabel ? " преф." : "";
            string clashes = _clashCounts is not null ? $", {rows.Sum(row => row.ClashCount)} колл." : "";
            return $"{rows.Count}{label} ({rows.Sum(row => row.WallCount)} стен{clashes})";
        }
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
