namespace CommonUtils.Commands;

/// <summary>
/// Marks a class as a Revit command handler that can be resolved through the dispatcher.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class CommandAttribute(string commandName) : Attribute
{
    public string CommandName { get; } = commandName ?? throw new ArgumentNullException(nameof(commandName));
}
