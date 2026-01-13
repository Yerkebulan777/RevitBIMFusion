using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using RevitBIMFusion.Commands.Infrastructure;

namespace RevitBIMFusion.Commands.Modules.Apartography;

[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ApartographyDispatchedCommand : DispatchedRevitCommand
{
    protected override string CommandId => CommandNames.Apartography;
}
