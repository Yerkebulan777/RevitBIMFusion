using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки AUTODIM: полный прогон с размерами и снимками шагов.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionCommand : RevitApplicationCommand<AutoDimensionHandler>;

/// <summary>Точка входа пункта AUTODIM → Settings: окно настроек алгоритма.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionSettingsCommand : RevitApplicationCommand<AutoDimensionSettingsHandler>;
