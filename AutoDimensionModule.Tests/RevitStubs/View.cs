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

public class View : Element
{
    public Document Document { get; } = new();
    public ElementId ViewTemplateId { get; set; } = ElementId.InvalidElementId;
    public bool Hidden { get; set; }
    public bool CategoryCanBeHidden { get; set; } = true;
    public bool RejectVisibilityChanges { get; set; }

    public bool CanCategoryBeHidden(ElementId id) => CategoryCanBeHidden;
    public bool GetCategoryHidden(ElementId id) => Hidden;
    public void SetCategoryHidden(ElementId id, bool hidden)
    {
        if (RejectVisibilityChanges)
        {
            throw new InvalidOperationException("Visibility cannot be restored");
        }
        Hidden = hidden;
    }
}
