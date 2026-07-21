using Autodesk.Revit.Attributes;
using RevitBIMFusion.Commands;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки: расставляет размеры на активном виде плана.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionCommand : RevitApplicationCommand<AutoDimensionCommandHandler>;
