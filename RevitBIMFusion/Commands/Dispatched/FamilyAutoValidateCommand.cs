using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class FamilyAutoValidateCommand : RevitApplicationCommand<FamilyAutoValidateHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class FamilyAutoValidateFolderCommand : RevitApplicationCommand<FamilyAutoValidateFolderHandler>;

[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class FamilyAutoValidateSettingsCommand : RevitApplicationCommand<FamilyAutoValidateSettingsHandler>;
