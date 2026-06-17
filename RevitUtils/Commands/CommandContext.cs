using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RevitUtils.Commands;

public sealed class CommandContext
{
    public ExternalCommandData ExternalCommandData { get; }

    public UIDocument UiDocument { get; }

    public Document Document { get; }

    public View ActiveView { get; }

    public Selection Selection { get; }

    private CommandContext(ExternalCommandData externalCommandData, UIDocument uiDocument, Document document)
    {
        ExternalCommandData = externalCommandData;
        UiDocument = uiDocument;
        Document = document;
        ActiveView = document.ActiveView;
        Selection = uiDocument.Selection;
    }

    public static CommandContext Create(ExternalCommandData externalCommandData)
    {
        if (externalCommandData is null)
        {
            throw new ArgumentNullException(nameof(externalCommandData));
        }

        if (externalCommandData.Application is null)
        {
            throw new ArgumentException("ExternalCommandData.Application is null.", nameof(externalCommandData));
        }

        if (externalCommandData.Application.ActiveUIDocument is null)
        {
            throw new InvalidOperationException("ActiveUIDocument is not available.");
        }

        UIDocument uiDocument = externalCommandData.Application.ActiveUIDocument;
        Document document = uiDocument.Document;

        return new CommandContext(externalCommandData, uiDocument, document);
    }
}
