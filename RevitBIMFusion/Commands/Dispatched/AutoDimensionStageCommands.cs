using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки: синие линии offset-контура периметра.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionPerimeterCommand : RevitApplicationCommand<AutoDimensionPerimeterHandler>;

/// <summary>Точка входа ribbon-кнопки: синие линии IFC-контура после локального merge.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionFinishCommand : RevitApplicationCommand<AutoDimensionFinishHandler>;

/// <summary>Точка входа ribbon-кнопки: синие линии помещений после offset и дотяга.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionOffsetCommand : RevitApplicationCommand<AutoDimensionOffsetHandler>;

/// <summary>Точка входа ribbon-кнопки: линии помещений после общего merge.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionMergeCommand : RevitApplicationCommand<AutoDimensionMergeHandler>;

/// <summary>Точка входа ribbon-кнопки: линии помещений после hole-пар и фильтра, включая отсев.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionFilterCommand : RevitApplicationCommand<AutoDimensionFilterHandler>;
