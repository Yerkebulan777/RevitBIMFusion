using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Infrastructure.Ui;

/// <summary>Экспорт требует активного документа, сохранённого на диск (нужен путь для DirectoryLocator).</summary>
public sealed class ExportAvailability : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        return ActiveDocumentHelper.TryGetSavedActiveDocument(applicationData, out _, out _);
    }
}
