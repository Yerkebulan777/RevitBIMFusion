using Autodesk.Revit.DB;

namespace ExportModule.Infrastructure;

/// <summary>Выбор активного драйвера принтера для Revit PrintManager. Отдельно от настроек печати (PrintSettingsManager) — это разные вещи: какой принтер используется vs какие параметры у него.</summary>
internal static class PrintDriverSelector
{
    /// <summary>Переключает PrintManager на printerName, если он ещё не выбран.</summary>
    public static void EnsureSelected(PrintManager printManager, string printerName)
    {
        if (!string.IsNullOrWhiteSpace(printerName)
            && !printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(printerName);
        }
    }
}
