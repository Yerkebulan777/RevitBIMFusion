using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using ExportModule.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

#if !REVIT2019
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class PdfDispatchedCommand : DispatchedRevitCommand<PdfExportCommandHandler>;
#endif
