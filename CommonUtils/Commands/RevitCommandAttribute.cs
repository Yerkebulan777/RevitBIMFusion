using System;

namespace CommonUtils.Commands;

/// <summary>
/// Marks a class as a Revit command handler that can be resolved through the dispatcher.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class RevitCommandAttribute : Attribute
{
    public RevitCommandAttribute(string commandId)
    {
        CommandId = commandId ?? throw new ArgumentNullException(nameof(commandId));
    }

    /// <summary>
    /// Unique identifier used to resolve the handler at runtime.
    /// </summary>
    public string CommandId { get; }
}
