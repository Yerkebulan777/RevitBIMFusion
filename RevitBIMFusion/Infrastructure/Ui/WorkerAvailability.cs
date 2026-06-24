using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Ui;

/// <summary>Worker доступен всегда — даже без открытого документа.
/// Worker сам открывает RVT-файл по task.FilePath и не требует активного документа.</summary>
public sealed class WorkerAvailability : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        return true;
    }
}
