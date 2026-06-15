using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using ExportModule.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
[CopyResultToClipboard]
public sealed class ExportModuleDispatchedCommand : DispatchedRevitCommand<ExportModuleCommandHandler>;
