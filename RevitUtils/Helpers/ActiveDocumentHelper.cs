using Autodesk.Revit.UI;

namespace RevitUtils.Helpers;

/// <summary>
/// Механика preflight «активный документ»: только проверки, без политики.
/// Формулировки сообщений и решения «что делать при неуспехе» — у вызывающих.
/// Причины возвращаются без завершающей точки — вызывающий сам форматирует.
/// </summary>
public static class ActiveDocumentHelper
{
    /// <summary>Активный UIDocument или null. Без требования сохранённого пути.</summary>
    public static UIDocument? GetActiveDocumentOrNull(UIApplication application) => application.ActiveUIDocument;

    /// <summary>Активный документ с путём для DirectoryLocator.</summary>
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
            path = FilePathHelper.TryGetWorksharingCentralPath(uiDoc.Document);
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
