namespace ElementInfoModule.Core;

/// <summary>Один геометрический элемент: категория, тип, Id и слоты основных параметров в фиксированном порядке.</summary>
public sealed record ElementInfoRecord(
    string Category,
    string Type,
    long Id,
    IReadOnlyList<ElementInfoParameter> Parameters);

/// <summary>Системный параметр. Пустое <see cref="Value"/> — слот есть для сортировки, в текст не пишется.</summary>
public readonly record struct ElementInfoParameter(string Name, string Value)
{
    public static ElementInfoParameter Empty { get; } = new("", "");
}
