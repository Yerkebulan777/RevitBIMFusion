using AutoDimensionModule.Core;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;

namespace AutoDimensionModule.Ui;

/// <summary>
/// Модальное окно выбора целевых планов. Возвращает только идентификаторы видов; чтение документа
/// и создание размеров выполняются в handler после закрытия окна.
/// </summary>
public partial class DimensionCopyWindow : Window
{
    private readonly ObservableCollection<DimensionCopyRow> _rows;
    private readonly ICollectionView _view;

    public DimensionCopyWindow(string sourceName, IEnumerable<DimensionCopyTargetRow> targets)
    {
        InitializeComponent();
        SourceLabel.Text = "Исходный вид: " + sourceName;
        _rows = [.. targets.Select(static target => new DimensionCopyRow(target))];
        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = Matches;
        RowList.ItemsSource = _view;
        foreach (DimensionCopyRow row in _rows)
        {
            row.PropertyChanged += Row_PropertyChanged;
        }

        UpdateCount();
    }

    /// <summary>Выбранные идентификаторы целевых видов; пустой список при отмене.</summary>
    public IReadOnlyList<long> SelectedIds { get; private set; } = [];

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DimensionCopyRow.Selected))
        {
            UpdateCount();
        }
    }

    private bool Matches(object item)
    {
        string query = SearchBox.Text.Trim();
        if (query.Length == 0 || item is not DimensionCopyRow row)
        {
            return true;
        }

        return row.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || row.Level.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private void Search_TextChanged(object sender, RoutedEventArgs e) => _view.Refresh();

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (DimensionCopyRow row in _view)
        {
            row.Selected = true;
        }
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (DimensionCopyRow row in _rows)
        {
            row.Selected = false;
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        SelectedIds = [.. _rows.Where(static row => row.Selected).Select(static row => row.Id)];
        if (SelectedIds.Count == 0)
        {
            MessageBox.Show(this, "Не выбран ни один целевой вид.", "AUTODIM", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }

    private void UpdateCount()
    {
        int selected = _rows.Count(static row => row.Selected);
        CountText.Text = $"Выбрано: {selected} из {_rows.Count}";
    }
}
