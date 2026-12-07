using Autodesk.Revit.Attributes;
using CommonUtils.Logging;
using RevitBIMFusion.Infrastructure;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportDataCommand() : RevitApplicationCommand<ExportDataHandler>(
    static () => new ExportDataHandler(AppServices.Exports, LoggerFactory.CreateLogger<ExportDataHandler>()));
