namespace Autodesk.Revit.DB;

// Тестовый ElementId: на net8 у хелпера long Value, равенство по значению — как в Revit.
public sealed class ElementId : IEquatable<ElementId>
{
    public ElementId(long value) => Value = value;

    public ElementId(int value) => Value = value;

    public static ElementId InvalidElementId { get; } = new(-1);

    public long Value { get; }

    public int IntegerValue => (int)Value;

    public bool Equals(ElementId? other) => other is not null && Value == other.Value;

    public override bool Equals(object? obj) => obj is ElementId other && Equals(other);

    public override int GetHashCode() => Value.GetHashCode();

    public static bool operator ==(ElementId? left, ElementId? right) => left is null ? right is null : left.Equals(right);

    public static bool operator !=(ElementId? left, ElementId? right) => !(left == right);

    public override string ToString() => Value.ToString();
}
