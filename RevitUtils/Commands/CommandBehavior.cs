using Autodesk.Revit.Attributes;

namespace RevitUtils.Commands;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CommandBehaviorAttribute(TransactionMode transactionMode, RegenerationOption regenerationOption) : Attribute
{
    public TransactionMode TransactionMode { get; } = transactionMode;

    public RegenerationOption RegenerationOption { get; } = regenerationOption;
}
