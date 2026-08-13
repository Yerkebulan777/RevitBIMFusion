using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Services;

internal sealed record DebugWorksets(
    Workset? Perimeter,
    Workset? Finish,
    Workset? Merge,
    Workset? Offset,
    Workset? BeforeCull,
    Workset? AfterCull,
    Workset? Final)
{
    public const string PerimeterName = "1 DIM Perim";
    public const string FinishName = "2 DIM Finish";
    public const string MergeName = "3 DIM Merge";
    public const string OffsetName = "4 DIM Offset";
    public const string BeforeCullName = "5 DIM BeforeCull";
    public const string AfterCullName = "6 DIM AfterCull";
    public const string FinalName = "7 DIM Final";

    public static readonly Color PerimeterColor = new(0, 0, 0);
    public static readonly Color PerimeterHangColor = new(255, 0, 0);
    public static readonly Color FinishColor = new(160, 160, 160);
    public static readonly Color MergeColor = new(0, 90, 200);
    public static readonly Color OffsetColor = new(0, 180, 180);
    public static readonly Color BeforeCullColor = new(255, 140, 0);
    public static readonly Color AfterCullColor = new(180, 0, 160);
    public static readonly Color FinalColor = new(0, 170, 50);

    public static DebugWorksets Ensure(Document doc, ILogger? logger)
    {
        if (!doc.IsWorkshared)
        {
            logger?.LogWarning("рабочие наборы: документ без совместной работы — стадии только цветом");
            return new DebugWorksets(null, null, null, null, null, null, null);
        }

        var existing = new Dictionary<string, Workset>(StringComparer.Ordinal);
        foreach (Workset workset in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
        {
            existing[workset.Name] = workset;
        }

        return new DebugWorksets(
            FindOrCreate(doc, existing, PerimeterName),
            FindOrCreate(doc, existing, FinishName),
            FindOrCreate(doc, existing, MergeName),
            FindOrCreate(doc, existing, OffsetName),
            FindOrCreate(doc, existing, BeforeCullName),
            FindOrCreate(doc, existing, AfterCullName),
            FindOrCreate(doc, existing, FinalName));
    }

    private static Workset FindOrCreate(Document doc, Dictionary<string, Workset> existing, string name)
    {
        if (existing.TryGetValue(name, out Workset? workset))
        {
            return workset;
        }

        return Workset.Create(doc, name);
    }

    /// <summary>Новые DetailLine наследуют активный набор — параметр «Рабочий набор» у свежей линии часто read-only.</summary>
    internal readonly struct Scope : IDisposable
    {
        private readonly WorksetTable? _table;
        private readonly WorksetId? _previous;

        public Scope(Document doc, Workset? workset)
        {
            if (workset is null)
            {
                _table = null;
                _previous = null;
                return;
            }

            _table = doc.GetWorksetTable();
            _previous = _table.GetActiveWorksetId();
            _table.SetActiveWorksetId(workset.Id);
        }

        public void Dispose()
        {
            if (_table is not null && _previous is not null)
            {
                _table.SetActiveWorksetId(_previous);
            }
        }
    }
}
