using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>
///     Collector and lookup extensions over the raw Revit API: the in-repo replacement for the
///     Nice3point.Revit.Extensions members this solution uses. Contracts match the package (2023.5.x line).
/// </summary>
public static class RevitExtensions
{
    /// <summary>Point of the face at the middle of its UV bounding box.</summary>
    public static XYZ GetCenter(this PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        return face.Evaluate(new UV((box.Min.U + box.Max.U) * 0.5, (box.Min.V + box.Max.V) * 0.5));
    }

    /// <summary>Creates a collector to search and filter all elements in the document.</summary>
    public static FilteredElementCollector CollectElements(this Document document)
    {
        return new FilteredElementCollector(document);
    }

    /// <summary>Creates a collector to search and filter elements visible in the specified view.</summary>
    public static FilteredElementCollector CollectElements(this Document document, ElementId viewId)
    {
        return new FilteredElementCollector(document, viewId);
    }

    /// <inheritdoc cref="FilteredElementCollector.OfClass(Type)" />
    public static FilteredElementCollector OfClass<T>(this FilteredElementCollector collector) where T : Element
    {
        return collector.OfClass(typeof(T));
    }

    /// <summary>Creates an <see cref="ElementId" /> handle with the given built-in category id.</summary>
    public static ElementId ToElementId(this BuiltInCategory category)
    {
        return new ElementId(category);
    }

    /// <summary>
    ///     Gets the element referenced by the input ElementId.
    ///     Use only where the element must exist; for a lookup that may miss, use <see cref="ToElementOrDefault" />.
    /// </summary>
    /// <exception cref="InvalidOperationException">The ElementId references no element in the document.</exception>
    public static Element ToElement(this ElementId id, Document document)
    {
        return document.GetElement(id) ?? throw new InvalidOperationException($"The document contains no element with the id {ElementIdHelper.GetRaw(id)}.");
    }

    /// <summary>Gets the element referenced by the input ElementId, or <see langword="null" /> when it is gone.</summary>
    public static Element? ToElementOrDefault(this ElementId id, Document document)
    {
        return document.GetElement(id);
    }

    /// <summary>Gets the element of type <typeparamref name="T" /> referenced by the input ElementId.</summary>
    /// <exception cref="InvalidOperationException">The ElementId references no element in the document.</exception>
    public static T ToElement<T>(this ElementId id, Document document) where T : Element
    {
        return (T)id.ToElement(document);
    }

    /// <summary>Retrieves the coordinates of the eight vertices of the box; the box <see cref="Transform" /> is not applied.</summary>
    public static XYZ[] ComputeVertices(this BoundingBoxXYZ box)
    {
        return
        [
            new(box.Min.X, box.Min.Y, box.Min.Z),
            new(box.Min.X, box.Min.Y, box.Max.Z),
            new(box.Min.X, box.Max.Y, box.Min.Z),
            new(box.Min.X, box.Max.Y, box.Max.Z),
            new(box.Max.X, box.Min.Y, box.Min.Z),
            new(box.Max.X, box.Min.Y, box.Max.Z),
            new(box.Max.X, box.Max.Y, box.Min.Z),
            new(box.Max.X, box.Max.Y, box.Max.Z),
        ];
    }

    /// <summary>Finds a parameter on the element, falling back to the parameter of its type.</summary>
    public static Parameter? FindParameter(this Element element, BuiltInParameter parameter)
    {
        Parameter? instance = element.get_Parameter(parameter);
        if (instance is not null)
        {
            return instance;
        }

        ElementId typeId = element.GetTypeId();
        return typeId == ElementId.InvalidElementId ? null : element.Document.GetElement(typeId)?.get_Parameter(parameter);
    }

    /// <summary>Finds a named parameter on the element, falling back to the parameter of its type.</summary>
    public static Parameter? FindParameter(this Element element, string parameterName)
    {
        Parameter? instance = element.LookupParameter(parameterName);
        if (instance is not null)
        {
            return instance;
        }

        ElementId typeId = element.GetTypeId();
        return typeId == ElementId.InvalidElementId ? null : element.Document.GetElement(typeId)?.LookupParameter(parameterName);
    }
}
