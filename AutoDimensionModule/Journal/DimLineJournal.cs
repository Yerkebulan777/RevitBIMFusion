using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Settings;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Journal;

internal static class DimLineJournal
{
    internal static readonly string Dimensions = DimensionSettingsCatalog.GetStageLogTitle(DimStep.Dimensions);

    internal static readonly string CreateDimensions = DimensionSettingsCatalog.GetStageLogTitle(DimStep.Creation);

    private const double DirectionMarkMm = 50;

    private static readonly DimLineSnapshots _snapshots = new();
    private static readonly List<(string Section, string Line)> _log = [];
    private static readonly Dictionary<string, Dictionary<int, long>> _drawn = [];
    private static readonly HashSet<(string Section, string Line)> _logged = [];
    private static readonly Regex TraceToken = new(@"#(\d+)", RegexOptions.CultureInvariant);

    private static readonly DimStep[] AllStepsInOrder = [.. DimensionSettingsCatalog.OrderedStages.Select(static stage => stage.Step)];

    private static IReadOnlyDictionary<DimStep, bool>? _debugEnabled;
    private static TraceIds? _traceIds;

    internal static void Reset(IReadOnlyDictionary<DimStep, bool>? debugEnabled = null)
    {
        _snapshots.Reset();
        _log.Clear();
        _drawn.Clear();
        _logged.Clear();
        _debugEnabled = debugEnabled;
        _traceIds = null;
    }

    internal static void SetTraceIds(TraceIds traceIds)
    {
        _traceIds = traceIds;
    }

    internal static bool IsDebugEnabled(DimStep step) => DimensionAlgorithmSettings.IsLayerShown(_debugEnabled, step);

    internal static void CaptureSnapshot(string style, IReadOnlyList<DimLine>? rooms, IReadOnlyList<DimLine>? perimeter = null)
    {
        bool debugEnabled = LogManager.IsEnabled(LogLevel.Debug) && IsSectionDebugEnabled(style);
        _snapshots.Capture(style, rooms, perimeter, debugEnabled);
    }

    internal static DebugLineHelper.PlanDebugLineAppearance CreateStageAppearance(View view, string style)
        => DebugLineHelper.CreateAppearance(view, style, DimLineStyles.GetColor(style), lineWeight: 5, showCategory: false);

    private static void HideStage(View view, DebugLineHelper.PlanDebugLineAppearance appearance)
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

    // Repeated checks of the same pair at the same axis write identical lines: keep the first one.
    internal static void LogStageMessageOnce(string section, string line)
    {
        if (IsStageLogEnabled(section) && _logged.Add((section, line)))
        {
            _log.Add((section, line));
        }
    }

    internal static void LogCreatedDimension(DimLine line, long dimensionId, string miss)
    {
        if (line.TraceId == 0 || !LogManager.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        string link = "#" + line.TraceId + " dimension=" + dimensionId
            + (line.Score is { } score ? " score=" + score.ToCompactString() : string.Empty);
        if (IsDebugEnabled(DimStep.Creation))
        {
            string hosts = FormatHosts(line);
            _log.Add((CreateDimensions, link + (hosts.Length == 0 ? string.Empty : " " + hosts) + miss));
        }
        else
        {
            LogStageMessage(DimLineStyles.CrossMerge, link);
        }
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

    internal static void DrawLines(Document doc, ViewPlan view, TraceIds traceIds, PlanViewRun run)
    {
        if (!LogManager.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        _traceIds = traceIds;
        DimLineStyles.EnsureAll(doc);

        foreach (DimLineSnapshots.Batch batch in _snapshots.WritePendingSnapshots(traceIds))
        {
            bool journalOnly = DimLineStyles.TryGetStep(batch.Style, out DimStep step) && DimensionSettingsCatalog.GetStage(step).JournalOnly;
            bool draw = !journalOnly && batch.Style != DimLineStyles.Text;
            DebugLineHelper.PlanDebugLineAppearance appearance = draw ? CreateStageAppearance(view, batch.Style) : default;

            RecordBatchSummaryAndChanges(batch);

            if (draw)
            {
                foreach (DimLineSnapshots.Entry entry in batch.Lines)
                {
                    DrawOne(doc, view, entry.Line, run, batch.Style, appearance);
                }

                HideStage(view, appearance);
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
            DrawOne(view.Document, view, line, run, DimLineStyles.References, appearance, FormatLineRow(line, "shared faces"));
        }

        HideStage(view, appearance);
    }

    // Одна линия в стиле этапа: линия статуса, метка направления, запись нарисованного Id и, при заданном, строка журнала.
    private static void DrawOne(Document doc, ViewPlan view, DimLine line, PlanViewRun run, string style, DebugLineHelper.PlanDebugLineAppearance appearance, string? logRow = null)
    {
        using Line? geometry = run.CreateLine(line);
        if (geometry is null)
        {
            return;
        }

        using OverrideGraphicSettings paint = CreateStatusOverrides(line.Weight);
        ElementId? detailId = DebugLineHelper.TryDraw(doc, view, geometry, paint, appearance.LineStyle);
        DrawDirectionMark(doc, view, geometry, line, appearance.LineStyle);
        if (detailId is not null)
        {
            GetOrCreateDrawnLayer(style)[line.TraceId] = ElementIdHelper.GetRaw(detailId);
        }

        if (logRow is not null)
        {
            LogStageMessage(style, logRow);
        }
    }

    internal static void WriteLog()
    {
        if (!LogManager.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        if (_traceIds is not null)
        {
            ProcessPendingSnapshots(_traceIds);
        }

        var handledSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (DimStep step in AllStepsInOrder)
        {
            if (!IsDebugEnabled(step))
            {
                continue;
            }

            string layerName = DimLineStyles.GetLayerName(step);
            string stageTitle = DimLineStyles.GetStageTitle(layerName);

            List<string> summaries = [];
            List<string> dropped = [];
            List<string> changedLines = [];
            List<string> messages = [];

            foreach ((string section, string line) in _log)
            {
                if (DimLineStyles.TryGetStep(section, out DimStep entryStep) && entryStep == step)
                {
                    handledSections.Add(section);
                    if (line.StartsWith("survived ", StringComparison.Ordinal))
                    {
                        summaries.Add(line);
                    }
                    else if (line.StartsWith("dropped: ", StringComparison.Ordinal))
                    {
                        dropped.Add(line);
                    }
                    else if (line.StartsWith("#", StringComparison.Ordinal) && line.Contains(" "))
                    {
                        changedLines.Add(line);
                    }
                    else
                    {
                        messages.Add(line);
                    }
                }
            }

            List<string> entries = [.. summaries, .. dropped, .. changedLines, .. messages];
            if (entries.Count == 0)
            {
                entries.Add("(no changes)");
            }

            _drawn.TryGetValue(layerName, out Dictionary<int, long>? drawn);
            WriteSection(stageTitle, entries, drawn, step);
        }

        foreach (IGrouping<string, (string Section, string Line)> group in _log
            .Where(e => !handledSections.Contains(e.Section))
            .GroupBy(static entry => entry.Section))
        {
            if (!IsSectionDebugEnabled(group.Key))
            {
                continue;
            }

            _drawn.TryGetValue(group.Key, out Dictionary<int, long>? drawn);
            string stageTitle = DimLineStyles.GetStageTitle(group.Key);
            DimLineStyles.TryGetStep(group.Key, out DimStep step);
            WriteSection(stageTitle, group.Select(static e => e.Line), drawn, step);
        }
    }

    private static void ProcessPendingSnapshots(TraceIds traceIds)
    {
        foreach (DimLineSnapshots.Batch batch in _snapshots.WritePendingSnapshots(traceIds))
        {
            RecordBatchSummaryAndChanges(batch);
        }
    }

    private static void RecordBatchSummaryAndChanges(DimLineSnapshots.Batch batch)
    {
        int total = batch.Lines.Length;
        int changedCount = batch.Lines.Count(static entry => entry.Change.Length > 0);
        int unchangedCount = total - changedCount;
        string summary = total == 0
            ? "survived 0"
            : changedCount == 0
            ? $"survived {total} (all unchanged)"
            : unchangedCount == 0
            ? $"survived {total} (all new/changed)"
            : $"survived {total} ({changedCount} changed, {unchangedCount} unchanged)";

        _log.Add((batch.Style, summary));

        if (batch.Dropped.Length > 0)
        {
            IEnumerable<string> dropped = batch.Dropped.Select(static id => "#" + id);
            _log.Add((batch.Style, "dropped: " + string.Join(" ", dropped)));
        }

        foreach (DimLineSnapshots.Entry entry in batch.Lines)
        {
            if (entry.Change.Length > 0)
            {
                _log.Add((batch.Style, FormatLineRow(entry.Line, entry.Change)));
            }
        }
    }

    private static bool IsSectionDebugEnabled(string section)
        => !DimLineStyles.TryGetStep(section, out DimStep step) || IsDebugEnabled(step);

    private static void WriteSection(string stageTitle, IEnumerable<string> lines, Dictionary<int, long>? drawn, DimStep step)
    {
        string[] body = [.. lines];
        string content = "## " + stageTitle + " (" + body.Length + ")\n" + string.Join("\n", body);
        string formatted = TraceToken.Replace(content, match => ReplaceTraceWithElementId(match, drawn, step));
        LogManager.ResolveLogger().Write(
            DateTime.Now,
            LogLevel.Debug,
            nameof(DimLineJournal),
            formatted,
            null);
    }

    private static long? FindEarlierDrawnElement(int trace, DimStep currentStep)
    {
        int index = Array.IndexOf(AllStepsInOrder, currentStep);
        if (index <= 0)
        {
            return null;
        }

        for (int i = index - 1; i >= 0; i--)
        {
            string layer = DimLineStyles.GetLayerName(AllStepsInOrder[i]);
            if (_drawn.TryGetValue(layer, out Dictionary<int, long>? layerDrawn) && layerDrawn.TryGetValue(trace, out long id))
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

    private static string ReplaceTraceWithElementId(Match match, Dictionary<int, long>? drawn, DimStep step)
    {
        int trace = int.Parse(match.Groups[1].Value);
        long? id = drawn != null && drawn.TryGetValue(trace, out long own) ? own : FindEarlierDrawnElement(trace, step);
        return id is long found ? found + "(t" + trace + ")" : match.Value;
    }

    private static OverrideGraphicSettings CreateStatusOverrides(BoundaryWeight weight)
    {
        Color color = weight switch
        {
            BoundaryWeight.Insulation => new Color(255, 165, 0),
            BoundaryWeight.RoomHole => new Color(128, 0, 128),
            BoundaryWeight.Brickwork => new Color(165, 42, 42),
            BoundaryWeight.Auxiliary => new Color(0, 191, 255),
            _ => new Color(255, 105, 180),
        };
        return new OverrideGraphicSettings()
            .SetProjectionLineColor(color)
            .SetProjectionLineWeight(5);
    }

    private static void DrawDirectionMark(
        Document doc,
        ViewPlan view,
        Line geometry,
        DimLine line,
        Element lineStyle)
    {
        XYZ shiftNormal = line.ShiftNormal;
        if (shiftNormal.IsZeroLength())
        {
            return;
        }

        XYZ middle = (geometry.GetEndPoint(0) + geometry.GetEndPoint(1)) * 0.5;
        XYZ tip = middle + (shiftNormal.Normalize() * UnitManager.MmToFoot(DirectionMarkMm));
        using OverrideGraphicSettings paint = CreateStatusOverrides(line.Weight);
        using Line markGeometry = Line.CreateBound(middle, tip);
        _ = DebugLineHelper.TryDraw(doc, view, markGeometry, paint, lineStyle);
    }

    private static string FormatLineRow(DimLine line, string change)
    {
        string text = "#" + line.TraceId;
        if (!string.IsNullOrEmpty(change))
        {
            text += change.StartsWith(" ", StringComparison.Ordinal) ? change : " " + change;
        }

        return text + " " + DimLineLogText.FormatGeometry(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset);
    }
}
