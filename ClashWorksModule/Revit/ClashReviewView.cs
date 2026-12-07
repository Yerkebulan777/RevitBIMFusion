using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashReviewView
{
    private const string OwnerField = "ViewUniqueId";
    private const string HighlightField = "HighlightedElements";
    private static readonly Guid _schemaId = new("73847323-7a23-48d4-a28f-38e594a0767d");

    public static (View3D View, string Origin) GetOrCreate(Document document)
    {
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        using Field owner = schema.GetField(OwnerField);
        const string name = NavisworksViewSelector.ServiceViewName;
        View3D? preview = ViewHelper.Find3DView(document, name);
        string origin;
        if (preview is not null)
        {
            if (preview.IsPerspective)
            {
                throw new InvalidOperationException($"Вид {name} должен быть ортогональным для просмотра коллизий.");
            }

            origin = "reused existing view";
            if (IsOwned(preview))
            {
                return (preview, origin);
            }
        }
        else
        {
            View3D? previous = ViewHelper.Find3DView(document, views => views.FirstOrDefault(view => !view.IsPerspective && IsOwned(view)));
            if (previous is not null)
            {
                string previousName = previous.Name;
                previous.Name = name;
                return (previous, $"renamed existing ClashWorks view '{previousName}'");
            }

            View3D? source = ViewHelper.Find3DView(document, views => NavisworksViewSelector.Select(
                views.Where(view => !view.IsPerspective), view => view.Name, matchPreferredNameExactly: true));
            if (source is not null && source.CanViewBeDuplicated(ViewDuplicateOption.Duplicate))
            {
                ElementId id = source.Duplicate(ViewDuplicateOption.Duplicate);
                preview = id.ToElement<View3D>(document);
                preview.Name = name;
                origin = $"duplicated view '{source.Name}' (id={ElementIdHelper.GetRaw(source.Id)})";
            }
            else
            {
                preview = ViewHelper.CreateIsometric3DView(document, name);
                origin = source is null
                    ? "created as a new isometric view (no eligible Navisworks view found)"
                    : $"created as a new isometric view (view '{source.Name}' with id={ElementIdHelper.GetRaw(source.Id)} cannot be duplicated)";
            }
        }

        using var entity = new Entity(schema);
        entity.Set(owner, preview.UniqueId);
        entity.Set<IList<ElementId>>(HighlightField, []);
        preview.SetEntity(entity);
        return (preview, origin);

        bool IsOwned(View3D view)
        {
            using Entity marker = view.GetEntity(schema);
            // Revit can copy extensible storage when duplicating a view.
            return marker.IsValid() && marker.Get<string>(owner) == view.UniqueId;
        }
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
