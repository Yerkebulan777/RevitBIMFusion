using Autodesk.Revit.Attributes;
using RevitUtils.Commands;
using WorkerBridge.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа для Worker-моста: выполняет BIM-команду по контракту TaskFile/ResultFile.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>;
