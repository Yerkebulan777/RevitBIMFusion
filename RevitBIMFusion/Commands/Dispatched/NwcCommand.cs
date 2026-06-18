using Autodesk.Revit.Attributes;
using ExportModule.Commands;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

// NWC export creates a temporary 3D view and cleans it up in finally — both require
// document modification. TransactionMode.Manual is mandatory; ReadOnly causes
// "Document is read-only" exceptions that were previously swallowed as warnings.
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class NwcCommand : RevitCommand<NwcHandler>;
