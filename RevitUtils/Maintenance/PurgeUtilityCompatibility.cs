using Autodesk.Revit.DB;

namespace RevitUtils.Maintenance;

[Obsolete("Use RevitUtils.Maintenance.TypePurgeUtility instead.", false)]
public static class RevitPurginqHelper
{
    public static IDictionary<int, ElementId> PurgeAndGetValidConstructionTypeIds(Document doc)
    {
        return TypePurgeUtility.PurgeAndGetValidConstructionTypeIds(doc);
    }
}
