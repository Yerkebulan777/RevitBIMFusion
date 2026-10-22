using Autodesk.Revit.UI;

namespace RevitUtils.Helpers;

public static class ActiveDocumentHelper
{
    public static UIDocument? GetActiveDocumentOrNull(UIApplication application) => application.ActiveUIDocument;

    public static bool TryGetSavedActiveDocument(
        UIApplication application, out UIDocument uiDocument, out string failureReason)
    {
        UIDocument? uiDoc = application.ActiveUIDocument;

        if (uiDoc is null)
        {
            uiDocument = null!;
            failureReason = "no active document";
            return false;
        }

        if (uiDoc.Document is not { IsValidObject: true })
        {
            uiDocument = null!;
            failureReason = "document is not valid";
            return false;
        }

        string? path = uiDoc.Document.PathName;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = FilePathHelper.GetCentralModelPath(uiDoc.Document);
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            uiDocument = null!;
            failureReason = "document is not saved to disk";
            return false;
        }

        uiDocument = uiDoc;
        failureReason = string.Empty;
        return true;
    }
}
