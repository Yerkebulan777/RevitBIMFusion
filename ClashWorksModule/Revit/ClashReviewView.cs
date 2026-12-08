using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashReviewView
{
    // No longer written. It stays so that the schema keeps its shape for the views tagged by earlier builds.
    private const string OwnerField = "ViewUniqueId";
    private const string HighlightField = "HighlightedElements";
    private static readonly Guid _schemaId = new("73847323-7a23-48d4-a28f-38e594a0767d");

    public static (View3D View, string Origin) GetOrCreate(Document document)
    {
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        (View3D preview, string? origin) = ViewHelper.GetOrCreateNavisworksView(document);
        if (preview.IsPerspective)
        {
            throw new InvalidOperationException($"Вид {preview.Name} должен быть ортогональным для просмотра коллизий.");
        }

        // A view highlighted by an earlier zoom keeps its marker, so those overrides are undone before new ones are set.
        using Entity marker = preview.GetEntity(schema);
        if (!marker.IsValid())
        {
            // A view taken over now starts without highlights; the first zoom stores the elements it colors.
            using var entity = new Entity(schema);
            entity.Set<IList<ElementId>>(HighlightField, []);
            preview.SetEntity(entity);
        }
        return (preview, origin ?? "reused existing view");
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
        if (uiDocument.ActiveView.Id == viewId)
        {
            return;
        }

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
        using SchemaBuilder builder = ClashStorage.CreatePublicSchemaBuilder(_schemaId, "RevitBIMFusionClashWorksReviewView");
        using FieldBuilder owner = builder.AddSimpleField(OwnerField, typeof(string));
        using FieldBuilder highlights = builder.AddArrayField(HighlightField, typeof(ElementId));
        return builder.Finish();
    }
}
