using Autodesk.Revit.Attributes;
using ExportModule.Commands;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>
/// Dispatched Revit command для кнопки «PDF» на риббоне.
/// </summary>
[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class PrinterPdfCommand : RevitCommand<PrinterPdfHandler>;
