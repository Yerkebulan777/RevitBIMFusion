using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки: экспорт активного документа в DWG.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportDwgCommand : RevitApplicationCommand<ExportDwgHandler>;
