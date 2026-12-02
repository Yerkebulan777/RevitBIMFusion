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
                _logger.LogWarning("Clash {Clash}: the active document is not the one the report was loaded for", focus.Issue.Name);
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
            _logger.LogWarning("Clash {Clash}: document {Model} is read-only or a family", issue.Name, document.Title);
            return "Для перехода к коллизии нужен редактируемый проект Revit.";
        }

        var (modelName, modelPath, centralPath) = GetProjectKey(document);
        var localElements = new List<Element>();
        var linkedElements = new List<Element>();
        var skipped = new List<string>();
        var missingLinks = new List<ClashElement>();
        List<LoadedLink>? loadedLinks = null;
        CollectElements();
        // Each missing link is checked against Manage Links and the disk; listed but unloaded links are loaded here.
        Dictionary<string, LinkFileCheck> linkChecks = missingLinks.ToDictionary(
            Source, item => LinkHelper.EnsureLinkLoaded(document, item.RevitPath, item.SourceModel, _logger));
        int autoLoaded = linkChecks.Values.Count(check => check.Status == LinkFileStatus.LoadedNow);
        if (autoLoaded > 0)
        {
            // A freshly loaded link turns missing elements into linked ones, so collect again.
            localElements.Clear();
            linkedElements.Clear();
            skipped.Clear();
            missingLinks.Clear();
            loadedLinks = null;
            CollectElements();
        }
        _logger.LogDebug(
            "Clash {Clash} in {Model}: local={Local}, linked={Linked}, skipped={Skipped}, missingLinks={Missing}, loadedLinks={LoadedLinks}",
            issue.Name, modelName, localElements.Count, linkedElements.Count, skipped.Count, missingLinks.Count, loadedLinks?.Count ?? 0);

        // Without the link the clash would be shown half-empty, so stop and name the file to load.
        if (missingLinks.Count > 0)
        {
            // Loaded paths show at once whether the link is really missing or only has a different path than the report.
            _logger.LogWarning("Clash {Clash} in {Model}: links not loaded: {Links}; loaded links: {LoadedPaths}",
                issue.Name, modelName, string.Join(", ", missingLinks.Select(Source)), string.Join(", ", (loadedLinks ?? []).Select(link => link.ModelPath)));
            string details = string.Join("; ", missingLinks.Select(item =>
                DescribeMissingLink(item, linkChecks.TryGetValue(Source(item), out LinkFileCheck check) ? check : default)));
            return $"Связь отсутствует: {details}. Загрузите её в проект и повторите — коллизия {issue.Name} не показана.";
        }

        using BoundingBoxXYZ? sectionBox = CreateSectionBox(localElements, skipped);
        if (skipped.Count > 0)
        {
            string reasons = string.Join(", ", skipped);
            _logger.LogWarning("Clash {Clash} in {Model} has skipped items: {Reasons}", issue.Name, modelName, reasons);
        }
        if (sectionBox is null)
        {
            _logger.LogWarning("Clash {Clash} in {Model}: no element with geometry in the active project (touchesProject={Touches})",
                issue.Name, modelName, issue.TouchesProject(modelName, modelPath, centralPath));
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
                : $"Коллизия {issue.Name} относится к другой модели: {string.Join(", ", sources)}. Откройте её или загрузите как связь.";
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

        // Zoom only after the view window is current and repainted; a zoom issued while it is still opening is lost.
        if (!ViewHelper.ActivateAndRefresh(uiDocument, view, _logger))
        {
            return "Не удалось открыть вид коллизии. Подробности см. в журнале надстройки.";
        }
        ElementId[] ids = localElements.Select(element => element.Id).ToArray();
        uiDocument.Selection.SetElementIds(ids);
        bool zoomed = ViewHelper.ZoomToBox(uiDocument, view, sectionBox);
        if (!zoomed)
        {
            _logger.LogWarning("Clash {Clash}: no open window for view {View}, zoom skipped", issue.Name, view.Name);
        }
        uiDocument.RefreshActiveView();

        string summary = linkedElements.Count > 0
            ? $"{issue.Name} · локальных: {ids.Length}, из связи: {linkedElements.Count}"
            : $"{issue.Name} · выбрано элементов: {ids.Length}";
        if (colorResult.LinkedColorFailed)
        {
            summary += " · не удалось окрасить элемент связи (проверьте шаблон фильтров вида)";
        }
        if (!zoomed)
        {
            summary += " · вид не удалось вписать, повторите";
        }
        if (autoLoaded > 0)
        {
            summary += $" · связь загружена автоматически: {autoLoaded}";
        }
        _logger.LogInformation("Clash {Clash} shown in {Model}: local={Local}, linked={Linked}, zoomed={Zoomed}, skipped={Skipped}",
            issue.Name, modelName, ids.Length, linkedElements.Count, zoomed, skipped.Count);
        return skipped.Count == 0 ? summary : summary + " · часть коллизии недоступна в активной модели";

        void CollectElements()
        {
            AddElement(issue.FirstElement, itemNumber: 1);
            AddElement(issue.SecondElement, itemNumber: 2);
        }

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
            bool linkLoaded = false;
            foreach (LoadedLink link in loadedLinks)
            {
                if (!item.MatchesProject(link.ModelName, link.ModelPath, link.CentralPath))
                {
                    continue;
                }

                linkLoaded = true;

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

            string source = Source(item);
            skipped.Add($"item {itemNumber} ID {item.Id} is from {source}");
            // A loaded link that lacks the element is a deleted element, not a missing link.
            if (!linkLoaded && (item.RevitPath is not null || item.SourceModel is not null) && !missingLinks.Any(missing => Source(missing) == source))
            {
                missingLinks.Add(item);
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

    private static string Source(ClashElement item) => item.RevitPath ?? item.SourceModel ?? "unrecognized model";

    // Tells the user which step fixes the link: re-export, add, reload or point Manage Links at the report's path.
    private static string DescribeMissingLink(ClashElement item, LinkFileCheck check)
    {
        string source = Source(item);
        string? reason = check.Status switch
        {
            LinkFileStatus.FileNotFound => "файл по этому пути не найден — проверьте путь или переэкспортируйте отчёт",
            LinkFileStatus.PathMismatch => $"в диспетчере связей эта связь подключена по другому пути: {check.LinkPath}",
            LinkFileStatus.NotInProject => item.RevitPath is null
                ? "связи с таким именем нет в диспетчере связей"
                : "файл найден, но связи нет в диспетчере связей — добавьте её",
            LinkFileStatus.LoadFailed => "связь есть в диспетчере связей, но Revit не смог её загрузить",
            LinkFileStatus.Loaded or LinkFileStatus.LoadedNow => "связь загружена, но не размещена в проекте — вставьте её через «Связать модель Revit» или проверьте путь",
            _ => null,
        };
        return reason is null ? source : $"{source} ({reason})";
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
