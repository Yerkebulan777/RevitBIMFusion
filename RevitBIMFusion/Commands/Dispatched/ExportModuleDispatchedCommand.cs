using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using ExportModule.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportModuleDispatchedCommand : DispatchedRevitCommand<ExportModuleCommandHandler>;
