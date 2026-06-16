using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using ExportModule.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>
/// Dispatched Revit command для кнопки «PDF» на риббоне.
/// Работает на R19+ (виртуальный принтер «Microsoft Print to PDF» встроен в Windows 10+).
/// </summary>
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class PrinterPdfCommand : RevitCommand<PrinterPdfHandler>;
