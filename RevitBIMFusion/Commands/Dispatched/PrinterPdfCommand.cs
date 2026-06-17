using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using ExportModule.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>
/// Dispatched Revit command для кнопки «PDF» на риббоне.
/// </summary>
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class PrinterPdfCommand : RevitCommand<PrinterPdfHandler>;
