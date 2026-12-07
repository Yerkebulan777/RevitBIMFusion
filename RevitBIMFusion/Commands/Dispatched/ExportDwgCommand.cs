using Autodesk.Revit.Attributes;
using CommonUtils.Logging;
using RevitBIMFusion.Infrastructure;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportDwgCommand() : RevitApplicationCommand<ExportDwgHandler>(
    static () => new ExportDwgHandler(AppServices.Exports, LoggerFactory.CreateLogger<ExportDwgHandler>()));
