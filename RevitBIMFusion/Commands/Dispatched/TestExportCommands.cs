using Autodesk.Revit.Attributes;
using RevitUtils.Commands;
using WorkerBridge.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Базовый класс тестовой команды экспорта: резолвит хендлер по типу-маркеру экспорта.</summary>
/// <remarks>Revit читает атрибуты [Transaction]/[Regeneration] без наследования (inherit: false),
/// поэтому каждый конечный класс команды обязан объявлять их сам.</remarks>
public abstract class TestExportCommand<TMarker> : RevitApplicationCommand<TestExportCommandHandler<TMarker>>
    where TMarker : struct, IExportTypeMarker
{
}

/// <summary>Тест экспорта в PDF: выбор .rvt → экспорт через боевой WorkerCommandHandler.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class TestPdfCommand : TestExportCommand<PdfMarker> { }

/// <summary>Тест экспорта в DWG: выбор .rvt → экспорт через боевой WorkerCommandHandler.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class TestDwgCommand : TestExportCommand<DwgMarker> { }

/// <summary>Тест экспорта в NWC: выбор .rvt → экспорт через боевой WorkerCommandHandler.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class TestNwcCommand : TestExportCommand<NwcMarker> { }

/// <summary>Тест экспорта в IFC: выбор .rvt → экспорт через боевой WorkerCommandHandler.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class TestIfcCommand : TestExportCommand<IfcMarker> { }

/// <summary>Тест экспорта в DATA: выбор .rvt → экспорт через боевой WorkerCommandHandler.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class TestDataCommand : TestExportCommand<DataMarker> { }
