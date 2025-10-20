namespace PdfTableExtractor.Services.UI;

/// <summary>
/// Provides user dialogs for file selection.
/// </summary>
public interface IFilePickerService
{
    /// <summary>
    /// Opens a dialog allowing the user to select a PDF file.
    /// </summary>
    /// <param name="initialDirectory">Optional starting folder for selection.</param>
    /// <returns>Absolute path to the selected file or null if the user cancelled selection.</returns>
    string? PickPdfFile(string? initialDirectory = null);
}
