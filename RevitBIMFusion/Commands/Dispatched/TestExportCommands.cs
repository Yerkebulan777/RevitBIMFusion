using Autodesk.Revit.Attributes;
using RevitUtils.Commands;
using WorkerBridge.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Тест экспорта: выбор формата и .rvt → экспорт через боевой WorkerCommandHandler.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class TestExportCommand : RevitApplicationCommand<TestExportCommandHandler> { }
