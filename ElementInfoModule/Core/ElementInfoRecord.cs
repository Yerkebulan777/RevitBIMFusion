namespace ElementInfoModule.Core;

public sealed record ElementInfoRecord(
    string Category,
    string Type,
    long Id,
    IReadOnlyList<ElementInfoParameter> Parameters);

public readonly record struct ElementInfoParameter(string Name, string Value)
{
    public static ElementInfoParameter Empty { get; } = new("", "");
}
