using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed class ClashListPlacementHandler(Action<IReadOnlyList<ClashTest>> onCompleted) : IExternalEventHandler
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
        try
        {
            var (modelName, modelPath, centralPath) = projectKey;
            bool? bySystem = ClashListPlacement.GroupBySystem(modelName);
            var placements = new Dictionary<long, ClashListPlacement?>();

            foreach (ClashIssue issue in tests.SelectMany(test => test.Issues))
            {
                issue.ListPlacement = FindLocalPlacement(issue.FirstElement) ?? FindLocalPlacement(issue.SecondElement) ?? ClashListPlacement.Missing;
            }

            ClashListPlacement? FindLocalPlacement(ClashElement? item)
            {
                if (item is null || !item.MatchesProject(modelName, modelPath, centralPath))
                {
                    return null;
                }
                if (!placements.TryGetValue(item.Id, out ClashListPlacement? placement))
                {
                    placement = ReadPlacement(document, item.Id, bySystem);
                    placements.Add(item.Id, placement);
                }
                return placement;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not group clashes by local element level and system");
            return;
        }

        onCompleted(tests);
    }

    private static ClashListPlacement? ReadPlacement(Document document, long rawId, bool? bySystem)
    {
        if (!ElementIdHelper.TryCreate(rawId, out ElementId id) || document.GetElement(id) is not { } candidate
            || candidate is RevitLinkInstance or ElementType)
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
