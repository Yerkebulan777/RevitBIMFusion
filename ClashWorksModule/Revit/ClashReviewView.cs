using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal static class ClashReviewView
{
    // No longer written. It stays so that the schema keeps its shape for the views tagged by earlier builds.
    private const string OwnerField = "ViewUniqueId";
    private const string HighlightField = "HighlightedElements";
    private static readonly Guid _schemaId = new("73847323-7a23-48d4-a28f-38e594a0767d");

    /// <summary>The ClashWorks review view; the origin says how it was made and is null for an existing one.</summary>
    public static (View3D View, string? Origin) GetOrCreate(Document document)
    {
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        (View3D preview, string? origin) = ViewHelper.GetOrCreateNavisworksView(document);
        if (preview.IsPerspective)
        {
            throw new InvalidOperationException($"Переключите вид «{preview.Name}» из перспективы в ортогональный.");
        }

        // The marker stores the highlighted elements, so the next zoom can undo their overrides; a view without it starts empty.
        using Entity marker = preview.GetEntity(schema);
        if (!marker.IsValid())
        {
            using var entity = new Entity(schema);
            entity.Set<IList<ElementId>>(HighlightField, []);
            preview.SetEntity(entity);
        }
        return (preview, origin);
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

    private static Schema CreateSchema()
    {
        using SchemaBuilder builder = ClashStorage.CreatePublicSchemaBuilder(_schemaId, "RevitBIMFusionClashWorksReviewView");
        using FieldBuilder owner = builder.AddSimpleField(OwnerField, typeof(string));
        using FieldBuilder highlights = builder.AddArrayField(HighlightField, typeof(ElementId));
        return builder.Finish();
    }
}
