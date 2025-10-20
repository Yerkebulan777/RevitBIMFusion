namespace PdfTableExtractor.Services.UI;

/// <summary>
/// Abstraction over UI dialogs to keep view models testable.
/// </summary>
public interface IDialogService
{
    void ShowInfo(string title, string message);
    void ShowWarning(string title, string message);
    void ShowError(string title, string message);
}



