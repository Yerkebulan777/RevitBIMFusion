using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal sealed class ClashWallScanHandler(Action<ClashWallScanSnapshot?> onCompleted) : IExternalEventHandler
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashWallScanHandler>();

    public Document? Request { get; set; }

    public static ClashWallScanSnapshot ScanActiveModel(Document document)
    {
        var entries = new List<(long WallId, string? Comment)>();
        using var collector = new FilteredElementCollector(document);
        foreach (Element element in collector.OfClass(typeof(Wall)).WhereElementIsNotElementType())
        {
            if (element is not Wall { WallType.Kind: WallKind.Basic } wall)
            {
                continue;
            }

            long rawId = ElementIdHelper.GetRaw(wall.Id);
            string? comment = wall.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
            entries.Add((rawId, comment));
        }

        ClashWallScanSnapshot snapshot = ClashWallScanSnapshot.Build(document.Title, entries);
        _logger.LogInformation("Basic wall scan in {Model}: walls={WallCount}, prefixes={PrefixCount}",
            document.Title, entries.Count, snapshot.Prefixes.Length);
        return snapshot;
    }

    public string GetName() => "RevitBIMFusion.ClashWorks.WallScan";

    public void Execute(UIApplication application)
    {
        Document? document = Request;
        Request = null;
        if (document is null)
        {
            return;
        }
        if (!document.IsValidObject)
        {
            onCompleted(null);
            return;
        }

        try
        {
            ClashWallScanSnapshot snapshot = ScanActiveModel(document);
            onCompleted(snapshot);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not scan basic walls in {Model}", document.Title);
            onCompleted(null);
        }
    }
}
