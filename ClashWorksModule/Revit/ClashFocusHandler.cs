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
    private sealed record LoadedLink(Document Document, string ModelName, string ModelPath, string? CentralPath);

    private const double MarginMm = 1000.0;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashFocusHandler>();
    private readonly ClashElementColorizer _colorizer = new();

    public (Document Document, ClashIssue Issue)? Request { get; set; }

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

            reportStatus(Focus(uiDocument, focus.Issue));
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
        FilePathHelper.TryGetCentralModelPath(document, _logger));

    private string Focus(UIDocument uiDocument, ClashIssue issue)
    {
        Document document = uiDocument.Document;
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            return "Для перехода к коллизии нужен редактируемый проект Revit.";
        }

        var (modelName, modelPath, centralPath) = GetProjectKey(document);
        var localElements = new List<Element>();
        var linkedElements = new List<Element>();
        var skipped = new List<string>();
        List<LoadedLink>? loadedLinks = null;
        AddElement(issue.FirstElement, itemNumber: 1);
        AddElement(issue.SecondElement, itemNumber: 2);

        using BoundingBoxXYZ? sectionBox = CreateSectionBox(localElements, skipped);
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

        (View3D view, ClashElementColorizer.ColorizeResult colorResult) = TransactionHelper.CreateTransaction(document, "Показать коллизию", () =>
        {
            View3D target = FindOrCreateReviewView(document);
            // A crop left on a reused Navisworks view would cut the clash out of the zoomed section box.
            if (target.CropBoxActive)
            {
                target.CropBoxActive = false;
            }
            target.IsSectionBoxActive = true;
            target.SetSectionBox(sectionBox);
            ClashElementColorizer.ColorizeResult applied = _colorizer.Apply(document, target, localElements, linkedElements.FirstOrDefault());
            return (target, applied);
        });
        _colorizer.CommitApplied(document, colorResult);

        if (uiDocument.ActiveView.Id != view.Id)
        {
            uiDocument.ActiveView = view;
        }
        ElementId[] ids = localElements.Select(element => element.Id).ToArray();
        uiDocument.Selection.SetElementIds(ids);
        ViewHelper.ZoomToBox(uiDocument, view, sectionBox);

        string summary = linkedElements.Count > 0
            ? $"{issue.Name} · локальных: {ids.Length}, из связи: {linkedElements.Count}"
            : $"{issue.Name} · выбрано элементов: {ids.Length}";
        if (colorResult.LinkedColorFailed)
        {
            summary += " · не удалось окрасить элемент связи (проверьте шаблон фильтров вида)";
        }
        return skipped.Count == 0 ? summary : summary + " · часть коллизии недоступна в активной модели";

        void AddElement(ClashElement? item, int itemNumber)
        {
            if (item is null)
            {
                skipped.Add($"item {itemNumber} has no Revit ID");
                return;
            }
            if (!ElementIdHelper.TryCreate(item.Id, out ElementId id))
            {
                skipped.Add($"item {itemNumber} ID {item.Id} is out of range");
                return;
            }
            if (item.MatchesProject(modelName, modelPath, centralPath))
            {
                Element? element = id.ToElement<Element>(document);
                if (element is null or RevitLinkInstance or ElementType)
                {
                    skipped.Add($"item {itemNumber} ID {item.Id} is not a local element instance");
                }
                else if (!localElements.Any(existing => existing.Id == id))
                {
                    localElements.Add(element);
                }
                return;
            }

            loadedLinks ??= GetLoadedLinks(document);
            foreach (LoadedLink link in loadedLinks)
            {
                if (!item.MatchesProject(link.ModelName, link.ModelPath, link.CentralPath))
                {
                    continue;
                }

                Element? linked = id.ToElement<Element>(link.Document);
                if (linked is not null and not RevitLinkInstance and not ElementType)
                {
                    if (!linkedElements.Any(existing => existing.Id == id && existing.Document.Equals(link.Document)))
                    {
                        linkedElements.Add(linked);
                    }
                    return;
                }
            }

            string source = item.RevitPath ?? item.SourceModel ?? "unrecognized model";
            skipped.Add($"item {itemNumber} ID {item.Id} is from {source}");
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

        double marginInFeet = UnitManager.MmToFoot(MarginMm);
        var margin = new XYZ(marginInFeet, marginInFeet, marginInFeet);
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

    private static View3D FindOrCreateReviewView(Document document)
    {
        View3D? existing = ViewHelper.Find3DView(document, views => ClashReviewViewSelector.Select(views.Where(view => !view.IsPerspective), view => view.Name));
        if (existing is not null)
        {
            return existing;
        }

        string viewName = ClashReviewViewSelector.GetUniqueDefaultViewName(ViewHelper.Get3DViewNames(document));
        return ViewHelper.CreateIsometric3DView(document, viewName);
    }

    private static List<LoadedLink> GetLoadedLinks(Document document)
    {
        var result = new List<LoadedLink>();
        foreach (Document linkDocument in LinkHelper.GetLoadedLinkDocuments(document))
        {
            string linkName = ClashReportReader.GetExportModelName(linkDocument.Title) ?? linkDocument.Title;
            string? centralPath = FilePathHelper.TryGetCentralModelPath(linkDocument, _logger);
            result.Add(new LoadedLink(linkDocument, linkName, linkDocument.PathName, centralPath));
        }

        return result;
    }
}
