using Autodesk.Revit.Attributes;
using RevitBIMFusion.Commands;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimContourVisibilityCommand : RevitApplicationCommand<DimContourVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimPerimVisibilityCommand : RevitApplicationCommand<DimPerimVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimFinishVisibilityCommand : RevitApplicationCommand<DimFinishVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimGapVisibilityCommand : RevitApplicationCommand<DimGapVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimRoomMergeVisibilityCommand : RevitApplicationCommand<DimRoomMergeVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimOffsetVisibilityCommand : RevitApplicationCommand<DimOffsetVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimExtendVisibilityCommand : RevitApplicationCommand<DimExtendVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimCrossMergeVisibilityCommand : RevitApplicationCommand<DimCrossMergeVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimWeightVisibilityCommand : RevitApplicationCommand<DimWeightVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimHolesVisibilityCommand : RevitApplicationCommand<DimHolesVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimSharedVisibilityCommand : RevitApplicationCommand<DimSharedVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimNestedVisibilityCommand : RevitApplicationCommand<DimNestedVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimExtraVisibilityCommand : RevitApplicationCommand<DimExtraVisibilityHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimOnlyDimensionsCommand : RevitApplicationCommand<DimOnlyDimensionsHandler>;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class DimDimensionsVisibilityCommand : RevitApplicationCommand<DimDimensionsVisibilityHandler>;
