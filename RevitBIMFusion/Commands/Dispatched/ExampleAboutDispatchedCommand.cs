using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using RevitModule.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExampleAboutDispatchedCommand : DispatchedRevitCommand<AboutCommandHandler>;
