using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки: экспорт активного документа в PDF.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ExportPdfCommand : RevitApplicationCommand<ExportPdfHandler>;
