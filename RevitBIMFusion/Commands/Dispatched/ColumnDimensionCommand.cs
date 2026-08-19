using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки: образмеривание колонн на активном виде.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ColumnDimensionCommand : RevitApplicationCommand<ColumnDimensionHandler>;
