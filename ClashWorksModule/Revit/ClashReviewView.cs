using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashReviewView
{
    private const string PreviewName = "3D_ClashWorks";
    private const string OwnerField = "ViewUniqueId";
    private const string HighlightField = "HighlightedElements";
    private static readonly Guid _schemaId = new("73847323-7a23-48d4-a28f-38e594a0767d");

    public static View3D GetOrCreate(Document document, ElementId originalViewId)
    {
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        using Field owner = schema.GetField(OwnerField);
        View3D? preview = ViewHelper.Find3DView(document, views => views.FirstOrDefault(view =>
        {
            if (view.Id == originalViewId || view.IsPerspective)
            {
                return false;
            }

            using Entity marker = view.GetEntity(schema);
            // Revit can copy extensible storage when duplicating a view.
            return marker.IsValid() && marker.Get<string>(owner) == view.UniqueId;
        }));
        if (preview is not null)
        {
            return preview;
        }

        string name = PreviewName;
        var takenNames = new HashSet<string>(ViewHelper.Get3DViewNames(document), StringComparer.OrdinalIgnoreCase);
        for (int suffix = 1; takenNames.Contains(name); suffix++)
        {
            name = $"{PreviewName} ({suffix})";
        }

        View3D? source = ViewHelper.Find3DView(document, views => ClashReviewViewSelector.Select(views.Where(view => !view.IsPerspective), view => view.Name));
        if (source is not null && source.CanViewBeDuplicated(ViewDuplicateOption.Duplicate))
        {
            ElementId id = source.Duplicate(ViewDuplicateOption.Duplicate);
            preview = id.ToElement<View3D>(document);
            preview.Name = name;
        }
        else
        {
            preview = ViewHelper.CreateIsometric3DView(document, name);
        }

        using var entity = new Entity(schema);
        entity.Set(owner, preview.UniqueId);
        entity.Set<IList<ElementId>>(HighlightField, []);
        preview.SetEntity(entity);
        return preview;
    }

    public static IList<ElementId> GetHighlightedElements(View3D view)
    {
        using Schema schema = Schema.Lookup(_schemaId);
        using Entity marker = view.GetEntity(schema);
        return marker.Get<IList<ElementId>>(HighlightField);
    }

    public static void SetHighlightedElements(View3D view, IList<ElementId> elementIds)
    {
        using Schema schema = Schema.Lookup(_schemaId);
        using Entity marker = view.GetEntity(schema);
        marker.Set(HighlightField, elementIds);
        view.SetEntity(marker);
    }

    public static View? FindReturnView(UIDocument uiDocument, ElementId originalViewId, ElementId previewViewId)
    {
        Document document = uiDocument.Document;
        if (originalViewId.ToElement<View>(document) is { } original)
        {
            return original;
        }

        // The original view can be deleted while the preview is open.
        IList<UIView> windows = uiDocument.GetOpenUIViews();
        try
        {
            foreach (UIView window in windows)
            {
                if (window.ViewId != previewViewId && window.ViewId.ToElement<View>(document) is { } openView)
                {
                    return openView;
                }
            }
        }
        finally
        {
            foreach (UIView window in windows)
            {
                window.Dispose();
            }
        }

        using FilteredElementCollector views = document.CollectElements().OfClass<View>();
        return views.Cast<View>().FirstOrDefault(view => view.Id != previewViewId && !view.IsTemplate && view.CanBePrinted);
    }

    public static void CloseWindow(UIDocument uiDocument, ElementId viewId)
    {
        IList<UIView> windows = uiDocument.GetOpenUIViews();
        try
        {
            windows.FirstOrDefault(window => window.ViewId == viewId)?.Close();
        }
        finally
        {
            foreach (UIView window in windows)
            {
                window.Dispose();
            }
        }
    }

    private static Schema CreateSchema()
    {
        using var builder = new SchemaBuilder(_schemaId);
        builder.SetSchemaName("RevitBIMFusionClashWorksReviewView");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        using FieldBuilder owner = builder.AddSimpleField(OwnerField, typeof(string));
        using FieldBuilder highlights = builder.AddArrayField(HighlightField, typeof(ElementId));
        return builder.Finish();
    }
}
