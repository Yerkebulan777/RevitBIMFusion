using Autodesk.Revit.DB.ExtensibleStorage;

namespace RevitUtils.Helpers;

public static class SchemaHelper
{
    public static SchemaBuilder CreatePublicSchemaBuilder(Guid id, string name)
    {
        var builder = new SchemaBuilder(id);
        try
        {
            builder.SetSchemaName(name);
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            return builder;
        }
        catch
        {
            builder.Dispose();
            throw;
        }
    }
}
