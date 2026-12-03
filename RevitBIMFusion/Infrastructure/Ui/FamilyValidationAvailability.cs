using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Infrastructure.Ui;

public sealed class FamilyValidationAvailability : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => ActiveDocumentHelper.TryGetSavedActiveDocument(applicationData, out _, out _);
}
