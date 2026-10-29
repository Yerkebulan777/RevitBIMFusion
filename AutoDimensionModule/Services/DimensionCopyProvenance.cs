using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

/// <summary>
/// Происхождение скопированного размера: исходный вид + UniqueId исходного размера.
/// Отдельная схема, штатная метка AUTODIM (<see cref="ExistingLinearDimensionPolicy"/>) не меняется.
/// </summary>
internal static class DimensionCopyProvenance
{
    private const string SourceField = "Source";
    private const string VersionField = "Version";
    private const int CurrentVersion = 1;
    private static readonly Guid SchemaId = new("9C4D7A21-5B3E-4F68-8A12-6D0E7C3B94F2");

    internal static string Encode(long sourceViewId, string sourceDimensionId)
        => sourceViewId.ToString(CultureInfo.InvariantCulture) + "|" + sourceDimensionId;

    internal static string Encode(View sourceView, Dimension source)
        => Encode(ElementIdHelper.GetRaw(sourceView.Id), source.UniqueId);

    internal static bool Write(Dimension dimension, string sourceKey)
    {
        try
        {
            var entity = new Entity(GetOrCreateSchema());
            entity.Set(VersionField, CurrentVersion);
            entity.Set(SourceField, sourceKey);
            dimension.SetEntity(entity);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            LogManager.ResolveLogger().Write(
                DateTime.Now,
                LogLevel.Warning,
                nameof(DimensionCopyProvenance),
                $"Copy provenance not written on dimension {dimension.Id}: {ex.Message}",
                null);
            return false;
        }
    }

    internal static string? Read(Dimension dimension)
    {
        try
        {
            if (Schema.Lookup(SchemaId) is not { } schema)
            {
                return null;
            }

            Entity entity = dimension.GetEntity(schema);
            if (!entity.IsValid() || entity.Get<int>(VersionField) != CurrentVersion)
            {
                return null;
            }

            string source = entity.Get<string>(SourceField);
            return string.IsNullOrEmpty(source) ? null : source;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
    }

    private static Schema GetOrCreateSchema()
    {
        if (Schema.Lookup(SchemaId) is { } schema)
        {
            return schema;
        }

        var builder = new SchemaBuilder(SchemaId);
        builder.SetSchemaName("RevitBIMFusionAutoDimCopy");
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.AddSimpleField(SourceField, typeof(string));
        builder.AddSimpleField(VersionField, typeof(int));
        return builder.Finish();
    }
}
