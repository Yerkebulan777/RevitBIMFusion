using ExportModule.Infrastructure;
using ExportModule.Infrastructure.Printers;
using RevitUtils.Diagnostics;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

VirtualPrinterBase[] printers = VirtualPrinterQueue.CreateSupportedPrinters(
[
    "Office",
    "PDF24-10",
    "PDF24-2",
    "PDF24",
    "PDF24-X",
    "PDF24-0",
    "PDFCreator",
]);

Equal("PDF24,PDF24-2,PDF24-10,PDFCreator",
    string.Join(",", printers.Select(x => x.VirtualPrinterName)));
Equal(@"SOFTWARE\PDF24\Services\PDF",
    ((Pdf24VirtualPrinter)printers[0]).RegistryPath);
Equal(@"SOFTWARE\PDF24\Services\PDF24-2",
    ((Pdf24VirtualPrinter)printers[1]).RegistryPath);

Equal(false, TaskExecutionWatch.IsProcessLoaded(
    TimeSpan.FromMilliseconds(99),
    TimeSpan.FromSeconds(1)));
Equal(true, TaskExecutionWatch.IsProcessLoaded(
    TimeSpan.FromMilliseconds(100),
    TimeSpan.FromSeconds(1)));
