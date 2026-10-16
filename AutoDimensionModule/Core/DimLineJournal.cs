using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// В секции линия — ElementId её DetailLine на этом слое. Нет линии слоя — ElementId последней DetailLine.
// #TraceId остаётся только у нерисованной.
internal static class DimLineJournal
{
    internal const string Dimensions = "Общие грани";

    // Штрих от середины — по нормали сдвига, от грани к размерной линии.
    private const double DirectionMarkMm = 50;
    private static readonly DimLineSnapshots _snapshots = new();
    // Строка лога с секцией: слой этапа (DimLineStyles) или Dimensions. В заголовке и строках — имя этапа.
    private static readonly List<(string Section, string Line)> _log = [];
    // Слой снимка → TraceId → DetailLine этого слоя. Подстановка # в секции слоя.
    private static readonly Dictionary<string, Dictionary<int, long>> _drawn = [];
    private static readonly Regex TraceToken = new(@"#(\d+)", RegexOptions.CultureInvariant);
    // Расшифровка веса: один хост — одна строка (блок «Веса» в начале лога).
    private static readonly HashSet<string> _weightNotes = [];

    // null — фильтр выключен (конец прогона / тесты).
    private static IReadOnlyDictionary<DimStep, bool>? _debugEnabled;

    internal static void Reset(IReadOnlyDictionary<DimStep, bool>? debugEnabled = null)
    {
        _snapshots.Reset();
        _log.Clear();
        _drawn.Clear();
        _weightNotes.Clear();
        _debugEnabled = debugEnabled;
    }

    internal static bool IsDebugEnabled(DimStep step) => DimensionAlgorithmSettings.LayerShown(_debugEnabled, step);

    internal static void Snap(string style, IReadOnlyList<DimLine>? rooms, IReadOnlyList<DimLine>? perimeter = null)
    {
        bool debugEnabled = LogManager.IsEnabled(LogLevel.Debug) && SectionDebugEnabled(style);
        _snapshots.Snap(style, rooms, perimeter, debugEnabled);
    }

    internal static DebugLineHelper.PlanDebugLineAppearance StageAppearance(View view, string style)
        => DebugLineHelper.CreateAppearance(view, style, DimLineStyles.ColorOf(style), lineWeight: 5, showCategory: false);

    internal static void HideStage(View view, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        if (appearance.LineStyle is GraphicsStyle graphics && graphics.GraphicsStyleCategory is Category category)
        {
            DimStyleToggle.SetShown(view, category, shown: false);
        }
    }

    // Полный журнал этапов — только Debug (Режим отладки).
    internal static void Note(string section, string line)
    {
        if (!LogManager.IsEnabled(LogLevel.Debug) || !SectionDebugEnabled(section))
        {
            return;
        }

        _log.Add((section, line));
    }

    internal static void NoteDimension(DimLine line, long dimensionId, string miss)
    {
        if (line.TraceId == 0 || !LogManager.IsEnabled(LogLevel.Debug) || !IsDebugEnabled(DimStep.Dimensions))
        {
            return;
        }

        string hosts = Hosts(line);
        _log.Add((Dimensions, "#" + line.TraceId + " dimension=" + dimensionId + (hosts.Length == 0 ? string.Empty : " " + hosts) + miss));
    }

    // Стены, чьи грани реально идут в размер. Свой Id перекрывает подпись принятого.
    private static string Hosts(DimLine line)
    {
        HashSet<long> own = DimLineLogText.OwnIds(line);
        var parts = new List<string>();
        foreach (long id in RoomLineDimensionIdCollector.CollectBoundElementIds(line))
        {
            parts.Add(DimLineLogText.Tag(line, own, id));
        }

        return parts.Count == 0 ? string.Empty : "hosts " + string.Join(" ", parts);
    }

    // traceIds — родители склеек прогона: строка «#a+#b→» называет исходные линии прошлых снимков.
    internal static void Draw(Document doc, ViewPlan view, IReadOnlyList<DimLine> witnesses, TraceIds traceIds, PlanViewRun run)
    {
        if (!LogManager.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        DimLineStyles.EnsureAll(doc);

        foreach (DimLineSnapshots.Batch batch in _snapshots.Drain(traceIds))
        {
            // 03 и 15 не рисуют линии снимка: 03 — только журнал, 15 — только контуры эталона (DrawTextContours).
            bool journalOnly = DimLineStyles.TryGetStep(batch.Style, out DimStep step) && DimensionSettingsCatalog.IsJournalOnly(step);
            bool draw = !journalOnly && batch.Style != DimLineStyles.Text;
            bool duplicateStage = batch.Style == DimLineStyles.DupRef;
            // 06 рисует все оставшиеся, 12 — все полные дубли, независимо от прошлого снимка.
            // 13 — как 06, но каждая строка полная и с prev: ElementId той же линии на более раннем слое.
            bool fullRows = batch.Style == DimLineStyles.Lines;
            bool allLines = batch.Style == DimLineStyles.Weight || duplicateStage || fullRows;
            DebugLineHelper.PlanDebugLineAppearance appearance = draw ? StageAppearance(view, batch.Style) : default;
            string stage = DimLineStyles.StageName(batch.Style);
            var same = new List<(string Detail, string Rooms)>();
            foreach (DimLineSnapshots.Entry entry in batch.Lines)
            {
                DrawLine(entry.Line, entry.Change);
            }

            // Неизменённые линии одного помещения — одна строка. Периметр без комнаты остаётся «same:».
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
                if (draw && selected && (allLines || change.Length > 0) && run.ToLine(line) is Line geometry)
                {
                    OverrideGraphicSettings paint = Paint(line.Weight);
                    detailId = DebugLineHelper.TryDraw(doc, view, geometry, paint, appearance.LineStyle);
                    DrawDirectionMark(doc, view, geometry, line, paint, appearance.LineStyle);
                }

                if (detailId is not null)
                {
                    Drawn(batch.Style)[line.TraceId] = ElementIdHelper.GetRaw(detailId);
                }

                if (change.Length == 0 && !fullRows)
                {
                    same.Add(("#" + line.TraceId + (detailId is null ? "=nodraw" : string.Empty), DimLineSnapshots.Rooms(line)));
                }
                else
                {
                    string nodraw = detailId is null ? " detail=nodraw" : string.Empty;
                    string row = change.Length > 0 ? change : " " + DimLineSnapshots.Facts(line);
                    string previous = fullRows && Earlier(line.TraceId, batch.Style) is long before ? " prev=" + before : string.Empty;
                    _log.Add((batch.Style, Format(line, stage, row) + previous + nodraw));
                }

                NoteWeight(doc, line);
            }
        }

        if (IsDebugEnabled(DimStep.Dimensions))
        {
            foreach (DimLine line in witnesses)
            {
                if (line.TraceId != 0 && line.DimensionElementIds.Count > 0)
                {
                    _log.Add((Dimensions, "#" + line.TraceId + " witnesses=" + string.Join(",", line.DimensionElementIds)));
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

        DebugLineHelper.PlanDebugLineAppearance appearance = StageAppearance(view, DimLineStyles.References);
        foreach (DimLine line in lines)
        {
            using Line? geometry = run.ToLine(line);
            if (geometry is null)
            {
                continue;
            }

            using OverrideGraphicSettings paint = Paint(line.Weight);
            ElementId? id = DebugLineHelper.TryDraw(view.Document, view, geometry, paint, appearance.LineStyle);
            DrawDirectionMark(view.Document, view, geometry, line, paint, appearance.LineStyle);
            if (id is not null)
            {
                long raw = ElementIdHelper.GetRaw(id);
                Drawn(DimLineStyles.References)[line.TraceId] = raw;
            }

            Note(DimLineStyles.References, Format(line, "Отбор общих граней", string.Empty));
        }

        HideStage(view, appearance);
    }

    // Одна запись на секцию, заголовок «## <этап> (<строк>)»: grep по имени этапа находит его. Порядок — по слоям, «Общие грани» последними.
    internal static void Write()
    {
        if (_log.Count == 0 || !LogManager.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        if (_weightNotes.Count > 0 && IsDebugEnabled(DimStep.Weight))
        {
            WriteSection("Веса", _weightNotes);
        }

        foreach (IGrouping<string, (string Section, string Line)> section in _log
            .GroupBy(static entry => entry.Section)
            .OrderBy(static group => group.Key == Dimensions ? int.MaxValue : Array.IndexOf(DimLineStyles.All, group.Key)))
        {
            if (!SectionDebugEnabled(section.Key))
            {
                continue;
            }

            WriteSection(section.Key, section.Select(static entry => entry.Line));
        }
    }

    private static bool SectionDebugEnabled(string section)
        => section == Dimensions
            ? IsDebugEnabled(DimStep.Dimensions)
            : !DimLineStyles.TryGetStep(section, out DimStep step) || IsDebugEnabled(step);

    private static void WriteSection(string section, IEnumerable<string> lines)
    {
        string[] body = [.. lines];
        _drawn.TryGetValue(section, out Dictionary<int, long>? drawn);
        LogManager.ResolveLogger().Write(
            DateTime.Now,
            LogLevel.Debug,
            nameof(DimLineJournal),
            TraceToken.Replace("## " + DimLineStyles.StageName(section) + " (" + body.Length + ")\n" + string.Join("\n", body), match => ToElementId(match, section, drawn)),
            null);
    }

    // ElementId линии на ближайшем слое строго раньше section. «Общие грани» идут последними.
    private static long? Earlier(int trace, string section)
    {
        int index = section == Dimensions ? DimLineStyles.All.Length : Array.IndexOf(DimLineStyles.All, section);
        for (int i = index - 1; i >= 0; i--)
        {
            if (_drawn.TryGetValue(DimLineStyles.All[i], out Dictionary<int, long>? layer) && layer.TryGetValue(trace, out long id))
            {
                return id;
            }
        }

        return null;
    }

    private static Dictionary<int, long> Drawn(string style)
    {
        if (!_drawn.TryGetValue(style, out Dictionary<int, long>? drawn))
        {
            drawn = [];
            _drawn[style] = drawn;
        }

        return drawn;
    }

    // Имя типа хоста и причина веса — один раз на комбинацию (хост, вес, причина).
    private static void NoteWeight(Document doc, DimLine line)
    {
        if (!IsDebugEnabled(DimStep.Weight))
        {
            return;
        }

        if (line.HostId > 0)
        {
            Element? element = doc.GetElement(ElementIdHelper.Create(line.HostId));
            _ = _weightNotes.Add($"host={line.HostId} '{BoundaryWeightResolver.TypeName(element)}' {line.Weight} ({line.WeightWhy})");
        }
        else if (line.IsPerimeter)
        {
            _ = _weightNotes.Add("замыкание разрыва → Auxiliary (нет стены)");
        }
    }

    private static string ToElementId(Match match, string section, Dictionary<int, long>? drawn)
    {
        int trace = int.Parse(match.Groups[1].Value);
        // «ElementId(tN)»: ElementId свой на каждом слое, TraceId сквозной — grep «(tN)» находит линию на всех этапах.
        // Не рисовалась на слое секции — ElementId с ближайшего более раннего; нигде не рисовалась — «#N».
        long? id = drawn != null && drawn.TryGetValue(trace, out long own) ? own : Earlier(trace, section);
        return id is long found ? found + "(t" + trace + ")" : match.Value;
    }

    private static OverrideGraphicSettings Paint(BoundaryWeight weight)
        => new OverrideGraphicSettings()
            .SetProjectionLineColor(DimLineStyles.ColorOf(weight))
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

    private static string Format(DimLine line, string stage, string change)
        => "#" + line.TraceId + " " + stage + change + " "
            + DimLineLogText.Pose(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset);
}
