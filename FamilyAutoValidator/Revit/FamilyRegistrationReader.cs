using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using FamilyAutoValidator.Core;

namespace FamilyAutoValidator.Revit;

/// <summary>Чтение регистрационных данных семейства из скрытого хранилища плагина (порт FamilyStorage.GetData, только чтение).</summary>
public static class FamilyRegistrationReader
{
    private const string RegNumberField = "FamilyRegNumber";
    private const string VersionField = "FamilyVersion";
    private const string DataField = "FamilyData";

    private static readonly Guid SchemaGuid = new("756db4ea-ae39-4e89-9093-676f8ef7e667");

    public static void Read(Family family, FmFamilyEntry entry)
    {
        Schema? schema = Schema.Lookup(SchemaGuid);
        if (schema is null || schema.ReadAccessLevel != AccessLevel.Public)
        {
            return;
        }

        Entity entity = family.GetEntity(schema);
        if (entity.Schema is null)
        {
            return;
        }

        entry.RegNumber = entity.Get<Guid>(RegNumberField);
        entry.Version = entity.Get<int>(VersionField);
        entry.TypeData = entity.Get<string>(DataField);
    }
}
