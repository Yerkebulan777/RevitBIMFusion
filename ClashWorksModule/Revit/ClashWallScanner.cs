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

    public (Document Document, ClashWallScanScope Scope)? Request { get; set; }

    public static Element? ReadLocal(Document document, long rawId) =>
        ElementIdHelper.TryCreate(rawId, out ElementId id) ? document.GetElement(id) : null;

    public static ClashWallScanSnapshot ScanActiveModel(Document document, ClashWallScanScope scope, Func<long, Element?> readLocal)
    {
        var entries = new List<(long ElementId, ClashHostKind Kind, string? Mark)>();
        int wallCount = 0;
        int floorCount = 0;

        foreach (long rawId in scope.LocalIds())
        {
            switch (readLocal(rawId))
            {
                case Wall { WallType.Kind: WallKind.Basic } wall:
                    entries.Add((rawId, ClashHostKind.Wall, ReadMark(wall)));
                    wallCount++;
                    break;
                case Floor floor:
                    entries.Add((rawId, ClashHostKind.Floor, ReadMark(floor)));
                    floorCount++;
                    break;
            }
        }

        ClashWallScanSnapshot snapshot = ClashWallScanSnapshot.Build(document.Title, entries) with { SourceTests = scope.Tests };
        _logger.LogInformation("Host scan in {Model}: walls={WallCount}, floors={FloorCount}, prefixes={PrefixCount}",
            document.Title, wallCount, floorCount, snapshot.Prefixes.Length);
        return snapshot;
    }

    internal static string? ReadMark(Element instance) =>
        instance.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();

    /// <summary>
    /// Whether the rules still allow auto-fix for the elements about to change. The live type is checked besides the
    /// reported one: the report may name the insulation of a pipe, or an element replaced since the export.
    /// </summary>
    internal static bool IsCut(ClashWallGroupSettings groups, ClashHostKind kind, Element host, ClashOpeningElement other, string reportedType)
    {
        var key = new ClashGroupKey(kind, ClashWallPrefix.Extract(ReadMark(host)), reportedType);
        return groups.Classify(key) == ClashWallGroup.Cut
            && (other.Link is null
                || groups.Classify(key with { ElementType = ClashGroupKey.NormalizeType(other.Element.Name) }) == ClashWallGroup.Cut);
    }

    public string GetName() => "RevitBIMFusion.ClashWorks.WallScan";

    public void Execute(UIApplication application)
    {
        var pending = Request;
        Request = null;
        if (pending is not { } request)
        {
            return;
        }
        var (document, scope) = request;
        if (!document.IsValidObject)
        {
            onCompleted(null);
            return;
        }

        ClashWallScanSnapshot? snapshot;
        try
        {
            snapshot = ScanActiveModel(document, scope, id => ReadLocal(document, id));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not scan walls and floors in {Model}", document.Title);
            snapshot = null;
        }
        onCompleted(snapshot);
    }
}
