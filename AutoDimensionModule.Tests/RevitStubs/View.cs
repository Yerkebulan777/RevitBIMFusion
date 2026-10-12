namespace Autodesk.Revit.DB;

public class Element
{
    public virtual string Name => string.Empty;
}

public class Document
{
    public Dictionary<long, Element> Elements { get; } = [];

    public Element? GetElement(ElementId id) => Elements.GetValueOrDefault(id.Value);
}

public class View
{
    public Document Document { get; } = new();
}
