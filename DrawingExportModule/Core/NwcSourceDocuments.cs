using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace DrawingExportModule.Core;

// Revit can replace the whole path with just a detached title during opening.
// Pair events on the Revit UI thread, including nested opens of linked files.
public static class NwcSourceDocuments
{
    private static readonly Stack<string> Opening = new();
    private static readonly Dictionary<Document, string> Sources = new();

    public static void Subscribe(ControlledApplication app)
    {
        app.DocumentOpening += OnOpening;
        app.DocumentOpened += OnOpened;
        app.DocumentClosed += OnClosed;
    }

    public static void Unsubscribe(ControlledApplication app)
    {
        app.DocumentOpening -= OnOpening;
        app.DocumentOpened -= OnOpened;
        app.DocumentClosed -= OnClosed;
        Opening.Clear();
        Sources.Clear();
    }

    private static void OnOpening(object? sender, DocumentOpeningEventArgs args) => Opening.Push(args.PathName);

    private static void OnOpened(object? sender, DocumentOpenedEventArgs args)
    {
        if (Opening.Count == 0)
        {
            return;
        }

        string path = Opening.Pop();
        if (args.Status == RevitAPIEventStatus.Succeeded && args.Document is { IsLinked: false, IsDetached: true } doc
            && !string.IsNullOrWhiteSpace(path))
        {
            Sources[doc] = path;
        }
    }

    private static void OnClosed(object? sender, DocumentClosedEventArgs args)
    {
        if (Sources.Count == 0)
        {
            return;
        }

        foreach (Document doc in Sources.Keys.Where(d => !d.IsValidObject).ToArray())
        {
            Sources.Remove(doc);
        }
    }

    internal static string GetOpenedPath(Document doc) =>
        Sources.TryGetValue(doc, out string? path) ? path : string.Empty;
}
