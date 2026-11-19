using Autodesk.Revit.DB;
using CommonUtils.Helpers;

namespace RevitUtils.Helpers;

public static class SheetSectionHelper
{
    /// <summary>Раздел для имени экспорта: значение строкового параметра листа «раздел…проект», иначе <paramref name="folderSection"/>.</summary>
    public static string ResolveSection(this ViewSheet sheet, string folderSection)
    {
        IEnumerable<(string, string?)> stringParameters = sheet.Parameters
            .Cast<Parameter>()
            .Where(p => p.StorageType == StorageType.String)
            .Select(p => (Name: p.Definition.Name, Value: (string?)p.AsString()));

        return StringHelper.PickProjectSectionValue(stringParameters) ?? folderSection;
    }
}
