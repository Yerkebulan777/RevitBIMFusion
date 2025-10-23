namespace CommonUtils.Commands;

/// <summary>
/// Mutable wrapper that allows middlewares to update the message returned to Revit.
/// </summary>
public sealed class MessageWrapper
{
    public string Value { get; set; } = string.Empty;
}
