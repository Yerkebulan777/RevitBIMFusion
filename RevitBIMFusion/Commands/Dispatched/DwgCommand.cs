using Autodesk.Revit.Attributes;
using ExportModule.Commands;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class DwgCommand : RevitCommand<DwgHandler>;
