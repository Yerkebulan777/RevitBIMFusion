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
            _logger.LogError(ex, "Could not focus clash {Clash}", focus.Issue.Name);
            reportStatus("Не удалось показать коллизию. Подробности см. в журнале надстройки.");
        }
    }

    internal static (string ModelName, string ModelPath, string? CentralPath) GetProjectKey(Document document) => (
        ClashReportReader.GetExportModelName(document.Title) ?? document.Title,
        document.PathName,
        document.IsWorkshared ? FilePathHelper.GetCentralModelPath(document) : null);

    private static string Focus(UIDocument uiDocument, ClashIssue issue, bool useActiveView)
    {
        Document document = uiDocument.Document;
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            return "Для перехода к коллизии нужен редактируемый проект Revit.";
        }

        var (modelName, modelPath, centralPath) = GetProjectKey(document);
        var elements = new List<Element>();
        var skipped = new List<string>();
        AddElement(issue.FirstElement, itemNumber: 1);
        AddElement(issue.SecondElement, itemNumber: 2);

        using BoundingBoxXYZ? sectionBox = CreateSectionBox(elements, skipped);
        if (skipped.Count > 0)
        {
            string reasons = string.Join(", ", skipped);
            _logger.LogWarning("Clash {Clash} in {Model} has skipped items: {Reasons}", issue.Name, modelName, reasons);
        }
        if (sectionBox is null)
        {
            // A local element that is gone (often deleted as the fix) must not read as "another model".
            if (issue.TouchesProject(modelName, modelPath, centralPath))
            {
                return "В активном проекте не найдены элементы коллизии с геометрией.";
            }
            string[] sources = new[] { issue.FirstElement, issue.SecondElement }
                .Select(item => item?.RevitPath ?? item?.SourceModel)
                .OfType<string>()
                .Distinct()
                .ToArray();
            return sources.Length == 0
                ? "В активном проекте не найдены элементы коллизии с геометрией."
                : $"Коллизия {issue.Name} относится к другой модели: {string.Join(", ", sources)}. Откройте её.";
        }

        View3D view = TransactionHelper.CreateTransaction(document, "Показать коллизию", () =>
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
        IList<UIView> openViews = uiDocument.GetOpenUIViews();
        try
        {
            UIView? window = openViews.FirstOrDefault(openView => openView.ViewId == view.Id);
            window?.ZoomToFit();
        }
        finally
        {
            foreach (UIView openView in openViews)
            {
                openView.Dispose();
            }
        }

        string summary = $"{issue.Name} · выбрано элементов: {ids.Length}";
        return skipped.Count == 0 ? summary : summary + " · часть коллизии недоступна в активной модели";

        void AddElement(ClashElement? item, int itemNumber)
        {
            if (item is null)
            {
                skipped.Add($"item {itemNumber} has no Revit ID");
                return;
            }
            if (!item.MatchesProject(modelName, modelPath, centralPath))
            {
                string source = item.RevitPath ?? item.SourceModel ?? "unrecognized model";
                skipped.Add($"item {itemNumber} ID {item.Id} is from {source}");
                return;
            }
            if (!ElementIdHelper.TryCreate(item.Id, out ElementId id))
            {
                skipped.Add($"item {itemNumber} ID {item.Id} is out of range");
                return;
            }
            Element? element = id.ToElement<Element>(document);
            if (element is null or RevitLinkInstance or ElementType)
            {
                skipped.Add($"item {itemNumber} ID {item.Id} is not a local element instance");
            }
            else if (!elements.Any(existing => existing.Id == id))
            {
                elements.Add(element);
            }
        }
    }

    private static BoundingBoxXYZ? CreateSectionBox(IEnumerable<Element> elements, List<string> skipped)
    {
        var boxes = elements.Select(ReadBox).OfType<BoundingBoxXYZ>();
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

        BoundingBoxXYZ? ReadBox(Element element)
        {
            BoundingBoxXYZ? box = element.get_BoundingBox(null);
            if (box is null)
            {
                long id = ElementIdHelper.GetRaw(element.Id);
                skipped.Add($"element ID {id} has no model bounding box");
            }
            return box;
        }
    }
}
