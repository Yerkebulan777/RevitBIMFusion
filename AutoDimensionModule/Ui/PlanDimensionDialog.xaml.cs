using Autodesk.Revit.DB;
using System.Windows;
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

        ComboBoxHorizontalDimensionType.ItemsSource = dimensionTypes;
        ComboBoxHorizontalDimensionType.DisplayMemberPath = nameof(Element.Name);
        ComboBoxVerticalDimensionType.ItemsSource = dimensionTypes;
        ComboBoxVerticalDimensionType.DisplayMemberPath = nameof(Element.Name);

        ComboBoxHorizontalDimensionType.SelectedIndex = 0;
        ComboBoxVerticalDimensionType.SelectedIndex = 0;

        Closed += (_, _) =>
        {
            ComboBoxHorizontalDimensionType.ItemsSource = null;
            ComboBoxVerticalDimensionType.ItemsSource = null;
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (ComboBoxHorizontalDimensionType.SelectedItem is not DimensionType horizontalType
            || ComboBoxVerticalDimensionType.SelectedItem is not DimensionType verticalType)
        {
            DialogResult = false;
            return;
        }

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
