using Autodesk.Revit.Attributes;

namespace CommonUtils.Commands;

/// <summary>
/// Централизованное объявление поведения Revit-команды.
/// Применяется на dispatched-классе, наследуется потомками.
/// Значения по умолчанию: Manual transaction, Manual regeneration —
/// подходят для большинства read-only команд.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class CommandBehaviorAttribute : Attribute
{
    public TransactionMode TransactionMode { get; }
    public RegenerationOption Regeneration { get; }

    public CommandBehaviorAttribute(
        TransactionMode transactionMode = TransactionMode.Manual,
        RegenerationOption regeneration = RegenerationOption.Manual)
    {
        TransactionMode = transactionMode;
        Regeneration = regeneration;
    }
}
