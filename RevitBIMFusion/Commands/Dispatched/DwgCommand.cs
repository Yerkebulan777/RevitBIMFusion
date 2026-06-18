using Autodesk.Revit.Attributes;
using ExportModule.Commands;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DwgCommand : RevitCommand<DwgHandler>;
