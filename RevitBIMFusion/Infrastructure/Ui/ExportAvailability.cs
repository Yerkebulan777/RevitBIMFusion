using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Ui;

/// <summary>Экспорт требует активного документа, сохранённого на диск (нужен путь для DirectoryLocator).</summary>
public sealed class ExportAvailability : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        Document? doc = applicationData.ActiveUIDocument?.Document;
        return doc is { IsValidObject: true } && !string.IsNullOrWhiteSpace(doc.PathName);
    }
}
