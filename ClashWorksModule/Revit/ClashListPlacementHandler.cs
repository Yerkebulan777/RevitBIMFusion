using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed class ClashListPlacementHandler(Action<ClashWallScanSnapshot> onCompleted) : IExternalEventHandler
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashListPlacementHandler>();

    public (Document Document, IReadOnlyList<ClashTest> Tests,
        (string ModelName, string ModelPath, string? CentralPath) ProjectKey)? Request { get; set; }

    public string GetName() => "RevitBIMFusion.ClashWorks.ListPlacement";

    public void Execute(UIApplication application)
    {
        var pending = Request;
        Request = null;
        if (pending is not { } request || !request.Document.IsValidObject)
        {
            return;
        }

        var (document, tests, projectKey) = request;
        ClashWallScanSnapshot wallScan;
        try
        {
            var (modelName, modelPath, centralPath) = projectKey;
            bool? bySystem = ClashListPlacement.GroupBySystem(modelName);
            var placements = new Dictionary<long, ClashListPlacement?>();
            // Reuse local elements only within this read-only ExternalEvent.
            var elements = new Dictionary<long, Element?>();
            MergeLayers(document, tests, projectKey, ReadLocal);
            wallScan = ClashWallScanHandler.ScanActiveModel(document, new ClashWallScanScope(tests, projectKey), ReadLocal);

            foreach (ClashIssue issue in tests.SelectMany(test => test.Issues))
            {
                issue.ListPlacement = FindLocalPlacement(issue.FirstElement) ?? FindLocalPlacement(issue.SecondElement) ?? ClashListPlacement.Missing;
            }

            Element? ReadLocal(long rawId)
            {
                if (!elements.TryGetValue(rawId, out Element? element))
                {
                    element = ClashWallScanHandler.ReadLocal(document, rawId);
                    elements.Add(rawId, element);
                }
                return element;
            }

            ClashListPlacement? FindLocalPlacement(ClashElement? item)
            {
                if (item is null || !item.MatchesProject(modelName, modelPath, centralPath))
                {
                    return null;
                }
                if (!placements.TryGetValue(item.Id, out ClashListPlacement? placement))
                {
                    placement = ReadPlacement(document, ReadLocal(item.Id), item.Id, bySystem);
                    placements.Add(item.Id, placement);
                }
                return placement;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not group clashes by level, system and insulation host");
            return;
        }

        onCompleted(wallScan with { IncludesListPlacement = true });
    }

    private readonly record struct LinkedModel(Document Document, string Name, string Path, string? Central, string? TypeName);

    // Insulation lives in the model of its service, usually a link: only loaded models can tell which rows belong together.
    private static void MergeLayers(Document document, IReadOnlyList<ClashTest> tests,
        (string ModelName, string ModelPath, string? CentralPath) project, Func<long, Element?> readLocal)
    {
        var linkedModels = new List<LinkedModel>();
        var indexByDocument = new Dictionary<Document, int>();
        foreach ((RevitLinkInstance instance, Document linkDocument) in LinkHelper.EnumerateLoadedLinks(document))
        {
            string? typeName = ClashFocusHandler.TryGetLinkTypeName(document, instance);
            if (indexByDocument.TryGetValue(linkDocument, out int existingIndex))
            {
                if (string.IsNullOrWhiteSpace(linkedModels[existingIndex].TypeName) && !string.IsNullOrWhiteSpace(typeName))
                {
                    linkedModels[existingIndex] = linkedModels[existingIndex] with { TypeName = typeName };
                }
                continue;
            }

            indexByDocument.Add(linkDocument, linkedModels.Count);
            linkedModels.Add(new LinkedModel(
                linkDocument,
                ClashReportReader.GetExportModelName(linkDocument.Title) ?? linkDocument.Title,
                linkDocument.PathName,
                FilePathHelper.TryGetCentralModelPath(linkDocument, _logger),
                typeName));
        }

        foreach (ClashTest test in tests)
        {
            ClashIssue.MergeLayers(test.Issues, ReadLayer);
        }
        _logger.LogInformation("Clash rows merged with their insulation or lining: {Count}",
            tests.Sum(test => test.Issues.Count(issue => issue.IsInner)));

        (long HostId, ClashLayer Layer)? ReadLayer(ClashElement item)
        {
            Element? element = item.MatchesProject(project.ModelName, project.ModelPath, project.CentralPath)
                ? readLocal(item.Id)
                : ElementIdHelper.TryCreate(item.Id, out ElementId id) ? FindInLinkedModels(id, item, linkedModels) : null;

            return element is InsulationLiningBase layer
                ? (ElementIdHelper.GetRaw(layer.HostElementId), layer is DuctLining ? ClashLayer.Lining : ClashLayer.Insulation)
                : null;
        }
    }

    private static Element? FindInLinkedModels(ElementId id, ClashElement item, IReadOnlyList<LinkedModel> linkedModels)
    {
        bool anyExact = false;
        foreach (LinkedModel model in linkedModels)
        {
            if (!item.MatchesProject(model.Name, model.Path, model.Central))
            {
                continue;
            }

            anyExact = true;
            if (id.ToElementOrDefault(model.Document) is { } found)
            {
                return found;
            }
        }

        if (anyExact)
        {
            return null;
        }

        foreach (LinkedModel model in linkedModels)
        {
            if (item.MatchesLink(model.Name, model.Path, model.Central, model.TypeName)
                && id.ToElementOrDefault(model.Document) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static ClashListPlacement? ReadPlacement(Document document, Element? candidate, long rawId, bool? bySystem)
    {
        if (candidate is null or RevitLinkInstance or ElementType)
        {
            return null;
        }

        Element source = candidate is InsulationLiningBase insulation
            ? document.GetElement(insulation.HostElementId) ?? candidate : candidate;
        Level? level = (source as MEPCurve)?.ReferenceLevel
            ?? document.GetElement(source.LevelId) as Level
            ?? LevelFromParameter(source, BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)
            ?? LevelFromParameter(source, BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM)
            ?? LevelFromParameter(source, BuiltInParameter.SCHEDULE_LEVEL_PARAM);
        var listLevel = level is null ? ClashListLevel.Unassigned : new ClashListLevel(level.Name, level.ProjectElevation);
        string? systemName = bySystem is false ? null : source.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString();
        return new ClashListPlacement(listLevel, ClashListPlacement.GroupLabel(bySystem, systemName, candidate.Name, rawId));
    }

    private static Level? LevelFromParameter(Element element, BuiltInParameter parameter) =>
        element.get_Parameter(parameter) is { StorageType: StorageType.ElementId } value
            ? element.Document.GetElement(value.AsElementId()) as Level : null;
}
