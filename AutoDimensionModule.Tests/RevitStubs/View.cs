namespace Autodesk.Revit.DB;

public class Element
{
    public virtual string Name => string.Empty;
}

public class Grid : Element;

public class Document
{
    public Dictionary<ElementId, Element> Elements { get; } = [];

    public Element? GetElement(ElementId id) => Elements.GetValueOrDefault(id);
}

public class View
{
    public Document Document { get; } = new();
}
