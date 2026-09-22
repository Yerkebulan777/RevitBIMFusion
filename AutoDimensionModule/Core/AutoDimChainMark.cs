using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace AutoDimensionModule.Core;

// Метка цепочек этого прогона. Кнопка «Размеры» находит их и прячет или показывает.
internal static class AutoDimChainMark
{
    private static readonly Guid SchemaId = new("6f2a9c14-8e37-4b5d-9a01-7c4e2d8b1f60");
    private static Schema? _schema;

    public static void Tag(Element element)
    {
        Schema schema = SchemaOrCreate();
        var entity = new Entity(schema);
        entity.Set("run", 1);
        element.SetEntity(entity);
    }

    public static List<ElementId> Collect(Document doc, View view)
    {
        Schema? schema = _schema ?? Schema.Lookup(SchemaId);
        if (schema is null)
        {
            return [];
        }

        _schema = schema;

        var ids = new List<ElementId>();
        using FilteredElementCollector collector = new(doc, view.Id);
        foreach (Dimension dimension in collector.OfClass(typeof(Dimension)).Cast<Dimension>())
        {
            if (dimension.GetEntity(schema).IsValid())
            {
                ids.Add(dimension.Id);
            }
        }

        return ids;
    }

    private static Schema SchemaOrCreate() => _schema ??= Schema.Lookup(SchemaId) ?? CreateSchema();

    private static Schema CreateSchema()
    {
        var builder = new SchemaBuilder(SchemaId);
        builder.SetSchemaName("AutoDimChain");
        builder.SetVendorId("RBIM");
        builder.AddSimpleField("run", typeof(int));
        return builder.Finish();
    }
}
