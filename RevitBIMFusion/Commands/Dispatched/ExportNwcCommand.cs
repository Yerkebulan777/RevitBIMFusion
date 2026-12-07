using Autodesk.Revit.Attributes;
using CommonUtils.Logging;
using RevitBIMFusion.Infrastructure;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportNwcCommand() : RevitApplicationCommand<ExportNwcHandler>(
    static () => new ExportNwcHandler(AppServices.Exports, LoggerFactory.CreateLogger<ExportNwcHandler>()));
