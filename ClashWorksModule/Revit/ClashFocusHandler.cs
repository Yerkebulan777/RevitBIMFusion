using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed class ClashFocusHandler(Action<string> reportStatus) : IExternalEventHandler
{
    private const string ReviewViewName = "RevitBIMFusion - ClashWorks";
    private const double MarginInFeet = 1.0 / 0.3048;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashFocusHandler>();

    public (Document Document, ClashIssue Issue, bool UseActiveView)? Request { get; set; }

    public string GetName() => "RevitBIMFusion.ClashWorks";

    public void Execute(UIApplication application)
    {
        var request = Request;
        Request = null;
        if (request is not { } focus)
        {
            return;
        }

        try
        {
            UIDocument? uiDocument = ActiveDocumentHelper.GetActiveDocumentOrNull(application);
            if (uiDocument is null || !focus.Document.IsValidObject || !uiDocument.Document.Equals(focus.Document))
            {
                reportStatus("Откройте модель, для которой загружен этот отчёт.");
                return;
            }

            reportStatus(Focus(uiDocument, focus.Issue, focus.UseActiveView));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not focus clash {Clash}", focus.Issue.Name);
            reportStatus($"Не удалось открыть коллизию. {ex.Message}");
        }
    }

    private static string Focus(UIDocument uiDocument, ClashIssue issue, bool useActiveView)
    {
        Document document = uiDocument.Document;
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            return "Для перехода к коллизии нужен редактируемый проект Revit.";
        }

        string modelName = ClashReportReader.GetExportModelName(document.Title) ?? document.Title;
        string? centralPath = document.IsWorkshared ? FilePathHelper.GetCentralModelPath(document) : null;
        string? centralName = centralPath is null ? null : ClashReportReader.GetExportModelName(centralPath);
        var elements = new List<Element>();
        AddElement(issue.FirstElement);
        AddElement(issue.SecondElement);

        using BoundingBoxXYZ? sectionBox = CreateSectionBox(elements);
        if (sectionBox is null)
        {
            return "В активном проекте не найдены элементы коллизии с геометрией.";
        }

        View3D view = TransactionHelper.CreateTransaction(document, "ClashWorks — показать коллизию", () =>
        {
            View3D target = useActiveView && uiDocument.ActiveView is View3D activeView
                ? activeView
                : ViewHelper.Find3DView(document, ReviewViewName) ?? ViewHelper.CreateIsometric3DView(document, ReviewViewName);
            target.IsSectionBoxActive = true;
            target.SetSectionBox(sectionBox);
            return target;
        });

        if (uiDocument.ActiveView.Id != view.Id)
        {
            uiDocument.ActiveView = view;
        }
        ElementId[] ids = elements.Select(element => element.Id).ToArray();
        uiDocument.Selection.SetElementIds(ids);
        UIView? window = uiDocument.GetOpenUIViews().FirstOrDefault(openView => openView.ViewId == view.Id);
        window?.ZoomToFit();
        return $"{issue.Name} · выбрано элементов: {ids.Length}";

        void AddElement(ClashElement? item)
        {
            if (item is null || (item.SourceModel is not null
                && !string.Equals(item.SourceModel, modelName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(item.SourceModel, centralName, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            if (!ElementIdHelper.TryCreate(item.Id, out ElementId id))
            {
                return;
            }
            Element? element = id.ToElement<Element>(document);
            if (element is not null and not RevitLinkInstance and not ElementType
                && !elements.Any(existing => existing.Id == id))
            {
                elements.Add(element);
            }
        }
    }

    private static BoundingBoxXYZ? CreateSectionBox(IEnumerable<Element> elements)
    {
        var boxes = elements.Select(element => element.get_BoundingBox(null)).OfType<BoundingBoxXYZ>();
        using IEnumerator<BoundingBoxXYZ> iterator = boxes.GetEnumerator();
        if (!iterator.MoveNext())
        {
            return null;
        }

        // Revit returns element bounding boxes aligned to the model axes.
        using BoundingBoxXYZ first = iterator.Current;
        using var bounds = new Outline(first.Min, first.Max);
        while (iterator.MoveNext())
        {
            using BoundingBoxXYZ box = iterator.Current;
            bounds.AddPoint(box.Min);
            bounds.AddPoint(box.Max);
        }

        var margin = new XYZ(MarginInFeet, MarginInFeet, MarginInFeet);
        return new BoundingBoxXYZ { Min = bounds.MinimumPoint - margin, Max = bounds.MaximumPoint + margin };
    }
}
