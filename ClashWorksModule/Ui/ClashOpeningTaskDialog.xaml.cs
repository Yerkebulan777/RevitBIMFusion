using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using System.Globalization;
using System.Windows;
using System.Windows.Interop;

namespace ClashWorksModule.Ui;

internal sealed record ClashOpeningOptions(FamilySymbol Symbol, double Clearance, double SizeStep, double ElevationStep);

internal sealed partial class ClashOpeningTaskDialog : Window
{
    private sealed record SymbolChoice(FamilySymbol Symbol, string Name);

    public ClashOpeningOptions? Options { get; private set; }

    public ClashOpeningTaskDialog(IntPtr owner, IReadOnlyList<FamilySymbol> symbols, bool isWall, bool isPipe)
    {
        InitializeComponent();
        _ = new WindowInteropHelper(this) { Owner = owner };
        Title = isWall ? "Задание на отверстие в стене" : "Задание на отверстие в перекрытии";
        Symbols.ItemsSource = symbols.Select(symbol => new SymbolChoice(symbol, symbol.Name))
            .OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        Symbols.SelectedIndex = symbols.Count == 1 ? 0 : -1;
        Clearance.Text = isPipe ? "50" : "75";
    }

    private void Submit(object sender, RoutedEventArgs args)
    {
        if (Symbols.SelectedItem is not SymbolChoice choice)
        {
            Validation.Text = "Выберите тип семейства.";
            return;
        }
        if (!ReadLength(Clearance.Text, out double clearance) || !ReadLength(SizeStep.Text, out double sizeStep)
            || !ReadLength(ElevationStep.Text, out double elevationStep) || sizeStep < 1)
        {
            Validation.Text = "Укажите зазор и шаг отметки от 0 до 10 000 мм, шаг размеров — от 1 до 10 000 мм.";
            return;
        }

        Options = new ClashOpeningOptions(choice.Symbol, UnitManager.MmToFoot(clearance),
            UnitManager.MmToFoot(sizeStep), UnitManager.MmToFoot(elevationStep));
        DialogResult = true;
    }

    private static bool ReadLength(string text, out double value) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.CurrentCulture, out value) && value is >= 0 and <= 10_000;
}
