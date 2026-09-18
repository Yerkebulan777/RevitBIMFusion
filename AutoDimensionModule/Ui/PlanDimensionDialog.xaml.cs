using Autodesk.Revit.DB;
using AutoDimensionModule.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AutoDimensionModule.Ui;

/// <summary>Диалог выбора типов линейных размеров для горизонтальных и вертикальных цепочек.</summary>
public partial class PlanDimensionDialog : Window
{
    /// <summary>Выбранные пользователем типы; null, пока диалог не подтверждён.</summary>
    public DimensionType? HorizontalDimensionType { get; private set; }

    public DimensionType? VerticalDimensionType { get; private set; }

    public PlanDimensionDialog(IReadOnlyList<DimensionType> dimensionTypes)
    {
        InitializeComponent();

        var typeNames = new string[dimensionTypes.Count];
        for (int i = 0; i < dimensionTypes.Count; i++)
        {
            typeNames[i] = dimensionTypes[i].Name;
        }

        PlanDimensionTypeNames? saved = PlanDimensionTypePreferences.TryLoad(PlanDimensionTypePreferences.FilePath);
        BindTypeCombo(ComboBoxHorizontalDimensionType, dimensionTypes, typeNames, saved?.Horizontal);
        BindTypeCombo(ComboBoxVerticalDimensionType, dimensionTypes, typeNames, saved?.Vertical);

        Closed += (_, _) =>
        {
            ComboBoxHorizontalDimensionType.ItemsSource = null;
            ComboBoxVerticalDimensionType.ItemsSource = null;
        };
    }

    private void BindTypeCombo(
        ComboBox combo,
        IReadOnlyList<DimensionType> types,
        IReadOnlyList<string> typeNames,
        string? savedName)
    {
        combo.ItemsSource = types;
        combo.DisplayMemberPath = nameof(Element.Name);
        combo.SelectedIndex = PlanDimensionTypePreferences.IndexOfName(typeNames, savedName);
        combo.SelectionChanged += (_, _) => PersistSelection();
    }

    private void PersistSelection()
    {
        if (ReadSelection() is not (DimensionType horizontalType, DimensionType verticalType))
        {
            return;
        }

        _ = PlanDimensionTypePreferences.TrySave(
            PlanDimensionTypePreferences.FilePath,
            new PlanDimensionTypeNames(horizontalType.Name, verticalType.Name));
    }

    private (DimensionType Horizontal, DimensionType Vertical)? ReadSelection()
    {
        return ComboBoxHorizontalDimensionType.SelectedItem is DimensionType horizontal
            && ComboBoxVerticalDimensionType.SelectedItem is DimensionType vertical
            ? (horizontal, vertical)
            : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (ReadSelection() is not (DimensionType horizontalType, DimensionType verticalType))
        {
            DialogResult = false;
            return;
        }

        PersistSelection();
        HorizontalDimensionType = horizontalType;
        VerticalDimensionType = verticalType;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Return or Key.Space)
        {
            Ok_Click(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }
}
