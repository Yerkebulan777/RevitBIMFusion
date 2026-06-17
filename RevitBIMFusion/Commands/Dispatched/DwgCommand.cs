using Autodesk.Revit.Attributes;
using RevitUtils.Commands;
using ExportModule.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class DwgCommand : RevitCommand<DwgHandler>;
