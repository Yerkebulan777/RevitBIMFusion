namespace CommonUtils.Commands;

/// <summary>
/// Marks a class as a Revit command handler that can be resolved through the dispatcher.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class RevitCommandAttribute(string commandId) : Attribute
{
    public string CommandId { get; } = commandId ?? throw new ArgumentNullException(nameof(commandId));
}
