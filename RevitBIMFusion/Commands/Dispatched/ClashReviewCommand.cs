using Autodesk.Revit.Attributes;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class ClashReviewCommand() : RevitApplicationCommand<ClashReviewHandler>(static () => new ClashReviewHandler());
