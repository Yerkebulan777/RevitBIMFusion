using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionCommand() : RevitApplicationCommand<AutoDimensionHandler>(static () => new AutoDimensionHandler());

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionSettingsCommand() : RevitApplicationCommand<AutoDimensionSettingsHandler>(static () => new AutoDimensionSettingsHandler());

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionCopyCommand() : RevitApplicationCommand<AutoDimensionCopyHandler>(static () => new AutoDimensionCopyHandler());
