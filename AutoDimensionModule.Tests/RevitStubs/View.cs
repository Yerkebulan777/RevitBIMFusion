namespace Autodesk.Revit.DB;

public class Element
{
    public virtual string Name => string.Empty;
}

public class Document
{
    // Вызов как у Revit API: instance-метод. Статикой его не сделать — сборка теста тогда не видит вызов.
#pragma warning disable CA1822
    public Element? GetElement(ElementId id) => null;
#pragma warning restore CA1822
}

public class View
{
    public Document Document { get; } = new();
}
