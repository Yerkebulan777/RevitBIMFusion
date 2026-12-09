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
        ViewTypeBox.Items.Add("Все типы видов");
        foreach (string typeName in _rows.Select(static row => row.ViewTypeName).Distinct().OrderBy(static name => name, StringComparer.CurrentCulture))
        {
            ViewTypeBox.Items.Add(typeName);
        }

        ViewTypeBox.SelectedIndex = 0;
        ViewTypeBox.SelectionChanged += (_, _) => _view.Refresh();
        foreach (DimensionCopyRow row in _rows)
        {
            row.PropertyChanged += Row_PropertyChanged;
        }

        UpdateCount();
    }

    /// <summary>Выбранные идентификаторы целевых видов; пустой список при отмене.</summary>
    public IReadOnlyList<long> SelectedIds { get; private set; } = [];

    /// <summary>Включить Debug-лог на этот запуск. Не сохраняется между запусками.</summary>
    public bool DetailedLog => DetailedLogBox.IsChecked == true;

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DimensionCopyRow.Selected))
        {
            UpdateCount();
        }
    }

    private bool Matches(object item)
    {
        if (item is not DimensionCopyRow row)
        {
            return true;
        }

        string? selectedType = ViewTypeBox.SelectedIndex <= 0 ? null : (string)ViewTypeBox.SelectedItem;
        return DimensionCopyFilter.Matches(row.Name, row.ViewTypeName, selectedType, SearchBox.Text);
    }

    private void Search_TextChanged(object sender, RoutedEventArgs e) => _view.Refresh();

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        SelectedIds = [.. _rows.Where(static row => row.Selected).Select(static row => row.Id)];
        if (SelectedIds.Count == 0)
        {
            MessageBox.Show(this, "Выберите хотя бы один вид.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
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
