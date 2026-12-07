using Autodesk.Revit.Attributes;
using CommonUtils.Logging;
using RevitBIMFusion.Infrastructure;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportIfcCommand() : RevitApplicationCommand<ExportIfcHandler>(
    static () => new ExportIfcHandler(AppServices.Exports, LoggerFactory.CreateLogger<ExportIfcHandler>()));
