using ExportModule.Infrastructure;
using ExportModule.Infrastructure.Printers;
using ExportModule.Services;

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

Equal(true, NwcViewName.Matches("3DNavisView"));
Equal(true, NwcViewName.Matches("3dnavisview"));
Equal(true, NwcViewName.Matches("3D Navis View"));
Equal(false, NwcViewName.Matches("Coordination"));

static IEnumerable<ElementDataAggregator.ElementSummary> GetSummaries()
{
    yield return new("Walls", "Basic Wall", ["Height"]);
    yield return new("Walls", "Basic Wall", ["Width"]);
}

List<ElementDataAggregator.CategoryTypeGroup> groups =
    ElementDataAggregator.GroupByCategoryAndType(GetSummaries());
Equal(1, groups.Count);
Equal(2, groups[0].Count);
