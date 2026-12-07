using Autodesk.Revit.Attributes;
using CommonUtils.Logging;
using RevitBIMFusion.Infrastructure;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportPdfCommand() : RevitApplicationCommand<ExportPdfHandler>(
    static () => new ExportPdfHandler(AppServices.Exports, LoggerFactory.CreateLogger<ExportPdfHandler>()));
