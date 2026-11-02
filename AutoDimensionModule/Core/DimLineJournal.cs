using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal static class DimLineJournal
{
    internal static readonly string Dimensions = DimensionSettingsCatalog.GetStageLogTitle(DimStep.Dimensions);

    internal static readonly string CreateDimensions = DimensionSettingsCatalog.GetStageLogTitle(DimStep.Creation);

    private const double DirectionMarkMm = 50;
    private static readonly DimLineSnapshots _snapshots = new();
    private static readonly List<(string Section, string Line)> _log = [];
    private static readonly Dictionary<string, Dictionary<int, long>> _drawn = [];
    private static readonly Regex TraceToken = new(@"#(\d+)", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> _weightNotes = [];

    private static IReadOnlyDictionary<DimStep, bool>? _debugEnabled;

    internal static void Reset(IReadOnlyDictionary<DimStep, bool>? debugEnabled = null)
    {
        _snapshots.Reset();
        _log.Clear();
        _drawn.Clear();
        _weightNotes.Clear();
        _debugEnabled = debugEnabled;
    }

    internal static bool IsDebugEnabled(DimStep step) => DimensionAlgorithmSettings.IsLayerShown(_debugEnabled, step);

    internal static void CaptureSnapshot(string style, IReadOnlyList<DimLine>? rooms, IReadOnlyList<DimLine>? perimeter = null)
    {
        bool debugEnabled = LogManager.IsEnabled(LogLevel.Debug) && IsSectionDebugEnabled(style);
        _snapshots.Capture(style, rooms, perimeter, debugEnabled);
    }

    internal static DebugLineHelper.PlanDebugLineAppearance CreateStageAppearance(View view, string style)
        => DebugLineHelper.CreateAppearance(view, style, DimLineStyles.GetColor(style), lineWeight: 5, showCategory: false);

    internal static void HideStage(View view, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        if (appearance.LineStyle is GraphicsStyle graphics && graphics.GraphicsStyleCategory is Category category)
        {
            DimStyleToggle.SetShown(view, category, shown: false);
        }
    }

    internal static bool IsStageLogEnabled(string section) => LogManager.IsEnabled(LogLevel.Debug) && IsSectionDebugEnabled(section);

    internal static void LogStageMessage(string section, string line)
    {
        if (!IsStageLogEnabled(section))
        {
            return;
        }

        _log.Add((section, line));
    }

    internal static void LogCreatedDimension(DimLine line, long dimensionId, string miss)
    {
        if (line.TraceId == 0 || !LogManager.IsEnabled(LogLevel.Debug) || !IsDebugEnabled(DimStep.Creation))
        {
            return;
        }

        string hosts = FormatHosts(line);
        _log.Add((CreateDimensions, "#" + line.TraceId + " dimension=" + dimensionId + (hosts.Length == 0 ? string.Empty : " " + hosts) + miss));
        // Stage-11 rows are keyed by trace id; this ties them to the dimension the user sees in Revit.
        LogStageMessage(DimLineStyles.CrossMerge, "#" + line.TraceId + " dimension=" + dimensionId);
    }

    private static string FormatHosts(DimLine line)
    {
        HashSet<long> own = DimLineLogText.CollectOwnBoundaryIds(line);
        var parts = new List<string>();
        foreach (long id in RoomLineDimensionIdCollector.CollectBoundElementIds(line))
        {
            parts.Add(DimLineLogText.FormatHostTag(line, own, id));
        }

        return parts.Count == 0 ? string.Empty : "hosts " + string.Join(" ", parts);
    }

    internal static void DrawLines(Document doc, ViewPlan view, IReadOnlyList<DimLine> witnesses, TraceIds traceIds, PlanViewRun run)
    {
        if (!LogManager.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        DimLineStyles.EnsureAll(doc);

        foreach (DimLineSnapshots.Batch batch in _snapshots.WritePendingSnapshots(traceIds))
        {
            bool journalOnly = DimLineStyles.TryGetStep(batch.Style, out DimStep step) && DimensionSettingsCatalog.GetStage(step).JournalOnly;
            bool draw = !journalOnly && batch.Style != DimLineStyles.Text;
            bool duplicateStage = batch.Style == DimLineStyles.DupRef;
            bool allLines = batch.Style == DimLineStyles.Weight || duplicateStage;
            DebugLineHelper.PlanDebugLineAppearance appearance = draw ? CreateStageAppearance(view, batch.Style) : default;
            string stage = DimLineStyles.GetStageTitle(batch.Style);
            var same = new List<(string Detail, string Rooms)>();
            foreach (DimLineSnapshots.Entry entry in batch.Lines)
            {
                DrawLine(entry.Line, entry.Change);
            }

            foreach (IGrouping<string, (string Detail, string Rooms)> group in same.GroupBy(static item => item.Rooms))
            {
                string rooms = group.Key.Length == 0 ? string.Empty : " room=" + group.Key;
                _log.Add((batch.Style, stage + " same" + rooms + ": " + string.Join(" ", group.Select(static item => item.Detail))));
            }

            if (batch.Dropped.Length > 0)
            {
                IEnumerable<string> dropped = batch.Dropped.Select(static id => "#" + id);
                _log.Add((batch.Style, stage + " drop: " + string.Join(" ", dropped)));
            }

            if (draw)
            {
                HideStage(view, appearance);
            }

            void DrawLine(DimLine line, string change)
            {
                ElementId? detailId = null;
                bool selected = !duplicateStage || line.AllFacesDuplicated;
                if (draw && selected && (allLines || change.Length > 0) && run.CreateLine(line) is Line geometry)
                {
                    OverrideGraphicSettings paint = CreateWeightOverrides(line.Weight);
                    detailId = DebugLineHelper.TryDraw(doc, view, geometry, paint, appearance.LineStyle);
                    DrawDirectionMark(doc, view, geometry, line, paint, appearance.LineStyle);
                }

                if (detailId is not null)
                {
                    GetOrCreateDrawnLayer(batch.Style)[line.TraceId] = ElementIdHelper.GetRaw(detailId);
                }

                if (change.Length == 0)
                {
                    same.Add(("#" + line.TraceId + (detailId is null ? "=nodraw" : string.Empty), DimLineSnapshots.FormatRoomIds(line)));
                }
                else
                {
                    string nodraw = detailId is null ? " detail=nodraw" : string.Empty;
                    string row = change.Length > 0 ? change : " " + DimLineSnapshots.FormatLineFacts(line);
                    _log.Add((batch.Style, FormatNumber(line, stage, row) + nodraw));
                }

                LogBoundaryWeight(doc, line);
            }
        }

        if (IsDebugEnabled(DimStep.Creation))
        {
            foreach (DimLine line in witnesses)
            {
                if (line.TraceId != 0 && line.DimensionElementIds.Count > 0)
                {
                    _log.Add((CreateDimensions, "#" + line.TraceId + " witnesses=" + string.Join(",", line.DimensionElementIds)));
                }
            }
        }
    }

    internal static void DrawReferences(ViewPlan view, IReadOnlyList<DimLine> lines, PlanViewRun run)
    {
        if (!LogManager.IsEnabled(LogLevel.Debug) || !IsDebugEnabled(DimStep.Dimensions) || lines.Count == 0)
        {
            return;
        }

        DebugLineHelper.PlanDebugLineAppearance appearance = CreateStageAppearance(view, DimLineStyles.References);
        foreach (DimLine line in lines)
        {
            using Line? geometry = run.CreateLine(line);
            if (geometry is null)
            {
                continue;
            }

            using OverrideGraphicSettings paint = CreateWeightOverrides(line.Weight);
            ElementId? id = DebugLineHelper.TryDraw(view.Document, view, geometry, paint, appearance.LineStyle);
            DrawDirectionMark(view.Document, view, geometry, line, paint, appearance.LineStyle);
            if (id is not null)
            {
                long raw = ElementIdHelper.GetRaw(id);
                GetOrCreateDrawnLayer(DimLineStyles.References)[line.TraceId] = raw;
            }

            LogStageMessage(DimLineStyles.References, FormatNumber(line, "shared faces", string.Empty));
        }

        HideStage(view, appearance);
    }

    internal static void WriteLog()
    {
        if (_log.Count == 0 || !LogManager.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        if (_weightNotes.Count > 0 && IsDebugEnabled(DimStep.Weight))
        {
            WriteSection("weights", _weightNotes);
        }

        foreach (IGrouping<string, (string Section, string Line)> section in _log
            .GroupBy(static entry => entry.Section)
            .OrderBy(static group => group.Key == Dimensions ? int.MaxValue : group.Key == CreateDimensions ? int.MaxValue - 1 : Array.IndexOf(DimLineStyles.All, group.Key)))
        {
            if (!IsSectionDebugEnabled(section.Key))
            {
                continue;
            }

            WriteSection(section.Key, section.Select(static entry => entry.Line));
        }
    }

    private static bool IsSectionDebugEnabled(string section)
        => section == Dimensions
            ? IsDebugEnabled(DimStep.Dimensions)
            : section == CreateDimensions
            ? IsDebugEnabled(DimStep.Creation)
            : !DimLineStyles.TryGetStep(section, out DimStep step) || IsDebugEnabled(step);

    private static void WriteSection(string section, IEnumerable<string> lines)
    {
        string[] body = [.. lines];
        _drawn.TryGetValue(section, out Dictionary<int, long>? drawn);
        LogManager.ResolveLogger().Write(
            DateTime.Now,
            LogLevel.Debug,
            nameof(DimLineJournal),
            TraceToken.Replace("## " + DimLineStyles.GetStageTitle(section) + " (" + body.Length + ")\n" + string.Join("\n", body), match => ReplaceTraceWithElementId(match, section, drawn)),
            null);
    }

    private static long? FindEarlierDrawnElement(int trace, string section)
    {
        int index = section == Dimensions || section == CreateDimensions ? DimLineStyles.All.Length : Array.IndexOf(DimLineStyles.All, section);
        for (int i = index - 1; i >= 0; i--)
        {
            if (_drawn.TryGetValue(DimLineStyles.All[i], out Dictionary<int, long>? layer) && layer.TryGetValue(trace, out long id))
            {
                return id;
            }
        }

        return null;
    }

    private static Dictionary<int, long> GetOrCreateDrawnLayer(string style)
    {
        if (!_drawn.TryGetValue(style, out Dictionary<int, long>? drawn))
        {
            drawn = [];
            _drawn[style] = drawn;
        }

        return drawn;
    }

    private static void LogBoundaryWeight(Document doc, DimLine line)
    {
        if (!IsDebugEnabled(DimStep.Weight))
        {
            return;
        }

        if (line.HostId > 0)
        {
            Element? element = doc.GetElement(ElementIdHelper.Create(line.HostId));
            _ = _weightNotes.Add($"host={line.HostId} '{BoundaryWeightResolver.GetElementTypeName(element)}' {line.Weight} ({line.WeightWhy})");
        }
        else if (line.IsPerimeter)
        {
            _ = _weightNotes.Add("gap closure -> Auxiliary (no wall)");
        }
    }

    private static string ReplaceTraceWithElementId(Match match, string section, Dictionary<int, long>? drawn)
    {
        int trace = int.Parse(match.Groups[1].Value);
        long? id = drawn != null && drawn.TryGetValue(trace, out long own) ? own : FindEarlierDrawnElement(trace, section);
        return id is long found ? found + "(t" + trace + ")" : match.Value;
    }

    private static OverrideGraphicSettings CreateWeightOverrides(BoundaryWeight weight)
        => new OverrideGraphicSettings()
            .SetProjectionLineColor(DimLineStyles.GetColor(weight))
            .SetProjectionLineWeight(5);

    private static void DrawDirectionMark(
        Document doc,
        ViewPlan view,
        Line geometry,
        DimLine line,
        OverrideGraphicSettings paint,
        Element lineStyle)
    {
        XYZ shiftNormal = line.ShiftNormal;
        if (shiftNormal.IsZeroLength())
        {
            return;
        }

        XYZ middle = (geometry.GetEndPoint(0) + geometry.GetEndPoint(1)) * 0.5;
        XYZ tip = middle + (shiftNormal.Normalize() * UnitManager.MmToFoot(DirectionMarkMm));
        _ = DebugLineHelper.TryDraw(doc, view, Line.CreateBound(middle, tip), paint, lineStyle);
    }

    private static string FormatNumber(DimLine line, string stage, string change)
        => "#" + line.TraceId + " " + stage + change + " "
            + DimLineLogText.FormatGeometry(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset);
}
