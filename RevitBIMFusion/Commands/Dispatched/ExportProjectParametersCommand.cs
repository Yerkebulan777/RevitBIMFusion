using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки: экспорт общих параметров проекта в ФОП Revit.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportProjectParametersCommand : RevitApplicationCommand<ProjectParametersExportHandler>;
