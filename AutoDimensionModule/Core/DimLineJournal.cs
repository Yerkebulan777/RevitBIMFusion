using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Снимки DimLine по ходу прогона и лог: создание, изменение, снятие, ElementId DetailLine.
// В логе линия названа ElementId своей последней DetailLine; #TraceId остаётся только у нерисованной.
internal static class DimLineJournal
{
    // Сторона цветной линии на снимке не читается. Штрих от середины — по нормали сдвига,
    // от измеряемой грани к размерной линии.
    private const double DirectionMarkMm = 50;
    private static int _nextId = 1;
    private static readonly List<StageBatch> _batches = [];
    private static readonly List<string> _log = [];
    private static readonly Dictionary<int, DimLine> _last = [];
    // Прошлый снимок каждого вида: [0] комнаты, [1] периметр. Снимок сверяет только виды, которые рисует.
    private static readonly HashSet<int>[] _previousIds = [[], []];
    private static readonly Dictionary<int, long> _lastDetail = [];
    private static readonly Regex TraceToken = new(@"#(\d+)", RegexOptions.CultureInvariant);
    // Расшифровка веса: один хост — одна строка (блок «Веса» в начале лога).
    private static readonly HashSet<string> _weightNotes = [];
    // Родители склеек, включая промежуточные, которые ни на одном снимке не появились.
    private static readonly Dictionary<int, int[]> _from = [];

    // null — вид на этом снимке не рисуется (и не снимается).
    private readonly record struct StageBatch(string Style, DimLine[]? Rooms, DimLine[]? Perimeter);

    internal static int NextId(params int[] from)
    {
        int id = _nextId++;
        if (from.Length > 0)
        {
            _from[id] = from;
        }

        return id;
    }

    internal static void Reset()
    {
        _nextId = 1;
        _batches.Clear();
        _log.Clear();
        _last.Clear();
        _previousIds[0] = [];
        _previousIds[1] = [];
        _lastDetail.Clear();
        _weightNotes.Clear();
        _from.Clear();
    }

    internal static void Snap(string style, IReadOnlyList<DimLine>? rooms, IReadOnlyList<DimLine>? perimeter = null)
        => _batches.Add(new StageBatch(style, rooms?.ToArray(), perimeter?.ToArray()));

    internal static DebugLineHelper.PlanDebugLineAppearance StageAppearance(View view, string style)
        => DebugLineHelper.CreateAppearance(view, style, DimLineStyles.ColorOf(style), lineWeight: 5, showCategory: false);

    internal static void HideStage(View view, DebugLineHelper.PlanDebugLineAppearance appearance)
    {
        if (appearance.LineStyle is GraphicsStyle graphics && graphics.GraphicsStyleCategory is Category category)
        {
            DimStyleToggle.Hide(view, category);
        }
    }

    internal static void Note(string line) => _log.Add(line);

    internal static void NoteDimension(DimLine line, long dimensionId)
    {
        if (line.TraceId == 0)
        {
            return;
        }

        string hosts = Hosts(line);
        _log.Add("#" + line.TraceId + " dimension=" + dimensionId + (hosts.Length == 0 ? string.Empty : " " + hosts));
    }

    // Стены, чьи грани реально идут в размер. Сегмент перекрывает подпись принятого Id.
    private static string Hosts(DimLine line)
    {
        var parts = new List<string>();
        foreach (long id in RoomLineDimensionIdCollector.CollectBoundElementIds(line))
        {
            var rooms = new List<long>();
            foreach (RoomBoundarySegment segment in line.Segments)
            {
                if (ElementIdHelper.GetRaw(segment.BoundaryElementId) != id)
                {
                    continue;
                }

                long room = ElementIdHelper.GetRaw(segment.Room.Id);
                if (room > 0)
                {
                    rooms.Add(room);
                }
            }

            line.AdoptedWhy.TryGetValue(id, out string? adopted);
            parts.Add(id + "=" + DimLineLogText.HostWhy(rooms, adopted));
        }

        return parts.Count == 0 ? string.Empty : "hosts " + string.Join(" ", parts);
    }

    internal static void Draw(Document doc, ViewPlan view, IReadOnlyList<DimLine> witnesses)
    {
        DimLineStyles.EnsureAll(doc);

        foreach (StageBatch batch in _batches)
        {
            DebugLineHelper.PlanDebugLineAppearance appearance = StageAppearance(view, batch.Style);
            var absorbed = new HashSet<int>();
            var same = new List<string>();
            HashSet<int>?[] seen = [Visit(batch.Rooms), Visit(batch.Perimeter)];

            if (same.Count > 0)
            {
                _log.Add(batch.Style + " same: " + string.Join(" ", same));
            }

            // Поглощённые склейкой уже названы в её строке; здесь — только снятые без следа.
            var dropped = new List<string>();
            for (int kind = 0; kind < seen.Length; kind++)
            {
                if (seen[kind] is not HashSet<int> ids)
                {
                    continue;
                }

                dropped.AddRange(_previousIds[kind]
                    .Where(id => !ids.Contains(id) && !absorbed.Contains(id))
                    .Select(static id => "#" + id));
                _previousIds[kind] = ids;
            }

            if (dropped.Count > 0)
            {
                _log.Add(batch.Style + " drop: " + string.Join(" ", dropped));
            }

            HideStage(view, appearance);

            HashSet<int>? Visit(DimLine[]? lines)
            {
                if (lines is null)
                {
                    return null;
                }

                var ids = new HashSet<int>();
                foreach (DimLine line in lines)
                {
                    if (line.TraceId != 0)
                    {
                        _ = ids.Add(line.TraceId);
                        DrawLine(line);
                    }
                }

                return ids;
            }

            void DrawLine(DimLine line)
            {
                Line? geometry = GeometryOf(line, batch.Style);
                ElementId? detailId = null;
                if (geometry is not null)
                {
                    OverrideGraphicSettings paint = Paint(line.Weight);
                    detailId = DebugLineHelper.TryDraw(doc, view, geometry, paint, appearance.LineStyle);
                    DrawDirectionMark(doc, view, geometry, line, paint, appearance.LineStyle);
                }

                string detail = "nodraw";
                if (detailId is not null)
                {
                    long raw = ElementIdHelper.GetRaw(detailId);
                    _lastDetail[line.TraceId] = raw;
                    detail = raw.ToString();
                }

                string change = Change(line, absorbed);
                if (change.Length == 0)
                {
                    same.Add("#" + line.TraceId + "=" + detail);
                }
                else
                {
                    _log.Add(Format(line, batch.Style, change) + " detail=" + detail);
                }

                NoteWeight(doc, view, line);
                _last[line.TraceId] = line;
            }
        }

        foreach (DimLine line in witnesses)
        {
            if (line.TraceId != 0 && line.DimensionElementIds.Count > 0)
            {
                _log.Add("#" + line.TraceId + " witnesses=" + string.Join(",", line.DimensionElementIds));
            }
        }
    }

    internal static void Write()
    {
        if (_log.Count == 0)
        {
            return;
        }

        LogManager.ResolveLogger().Write(
            DateTime.Now,
            LogLevel.Information,
            nameof(DimLineJournal),
            TraceToken.Replace(
                (_weightNotes.Count == 0 ? string.Empty : "Веса:\n" + string.Join("\n", _weightNotes) + "\n")
                + string.Join("\n", _log),
                ToElementId),
            null);
    }

    // Имя типа хоста и причина веса — один раз на комбинацию (хост, вес, причина).
    private static void NoteWeight(Document doc, ViewPlan view, DimLine line)
    {
        if (line.IsPerimeter && line.PerimeterHostId == 0)
        {
            _ = _weightNotes.Add("замыкание разрыва → Auxiliary (нет стены)");
            return;
        }

        long host;
        string why;
        Element? element;
        if (line.IsPerimeter)
        {
            host = line.PerimeterHostId;
            element = doc.GetElement(ElementIdHelper.Create(host));
            why = BoundaryWeightResolver.ResolveWithWhy(element, view).Why;
        }
        else
        {
            // Причина — от сегмента с весом линии, иначе от самого лёгкого (вес дал дописанный Id).
            // IsPerimeter — это пустые Segments, ветка сюда с пустыми не заходит.
            RoomBoundarySegment lightest = line.Segments[0];
            for (int i = 1; i < line.Segments.Count && lightest.Weight != line.Weight; i++)
            {
                if (line.Segments[i].Weight == line.Weight || line.Segments[i].Weight < lightest.Weight)
                {
                    lightest = line.Segments[i];
                }
            }

            host = ElementIdHelper.GetRaw(lightest.BoundaryElementId);
            if (host <= 0)
            {
                return;
            }

            element = doc.GetElement(ElementIdHelper.Create(host));
            why = lightest.WeightWhy;
        }

        if (host <= 0)
        {
            return;
        }

        _ = _weightNotes.Add($"host={host} '{BoundaryWeightResolver.TypeName(element)}' {line.Weight} ({why})");
    }

    private static string ToElementId(Match match)
        => _lastDetail.TryGetValue(int.Parse(match.Groups[1].Value), out long detail)
            ? detail.ToString()
            : match.Value;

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

    private static Line? GeometryOf(DimLine line, string style)
        => style is DimLineStyles.Contour or DimLineStyles.Perim
            ? line.Geometry
            : line.TryToLine(PlanDimensionSettings.CutZ);

    private static string Format(DimLine line, string style, string change)
        => "#" + line.TraceId + " " + style + change + " "
            + DimLineLogText.Pose(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset);

    // Пусто — линия не изменилась. Склейка перечисляет исходные линии прошлых снимков, минуя промежуточные.
    private static string Change(DimLine line, HashSet<int> absorbed)
    {
        if (!_last.TryGetValue(line.TraceId, out DimLine? previous))
        {
            if (!_from.ContainsKey(line.TraceId))
            {
                return " + " + Facts(line);
            }

            var sources = new SortedSet<int>();
            CollectSources(line.TraceId, sources);
            absorbed.UnionWith(sources);
            return " " + string.Join("+", sources.Select(static id => "#" + id)) + "→ " + Facts(line);
        }

        string delta = Delta(previous, line);
        return delta.Length == 0 ? string.Empty : " " + delta;
    }

    private static void CollectSources(int id, ISet<int> sources)
    {
        if (_last.ContainsKey(id) || !_from.TryGetValue(id, out int[]? parents))
        {
            _ = sources.Add(id);
            return;
        }

        foreach (int parent in parents)
        {
            CollectSources(parent, sources);
        }
    }

    private static string Facts(DimLine line)
    {
        string length = UnitManager.FootToWholeMm(line.Length).ToString("0") + "мм";
        string text = line.Weight + " " + length;
        if (line.Rooms.Count > 0)
        {
            long roomId = ElementIdHelper.GetRaw(line.Dominant.Room.Id);
            text += " room=" + roomId;
            ElementId host = line.Dominant.BoundaryElementId;
            if (host != ElementId.InvalidElementId)
            {
                text += " host=" + ElementIdHelper.GetRaw(host);
            }
        }

        if (line.DimensionElementIds.Count > 0)
        {
            text += " witnesses=" + string.Join(",", line.DimensionElementIds);
        }

        return text;
    }

    private static string Delta(DimLine previous, DimLine line)
    {
        var parts = new List<string>();
        double perpMm = UnitManager.FootToWholeMm(line.PerpOffset - previous.PerpOffset);
        if (Math.Abs(perpMm) >= 1)
        {
            parts.Add("Δperp=" + perpMm.ToString("+0;-0") + "мм");
        }

        double minMm = UnitManager.FootToWholeMm(line.AlongMin - previous.AlongMin);
        double maxMm = UnitManager.FootToWholeMm(line.AlongMax - previous.AlongMax);
        if (Math.Abs(minMm) >= 1 || Math.Abs(maxMm) >= 1)
        {
            parts.Add("Δalong=" + minMm.ToString("+0;-0") + "/" + maxMm.ToString("+0;-0") + "мм");
        }

        if (previous.Geometry is Line before
            && line.Geometry is Line after
            && Moved(before, after))
        {
            parts.Add("Δgeom");
        }

        if (previous.Weight != line.Weight)
        {
            parts.Add(previous.Weight + "→" + line.Weight);
        }

        return string.Join(" ", parts);
    }

    private static bool Moved(Line before, Line after)
    {
        double tolerance = UnitManager.MmToFoot(1);
        return before.GetEndPoint(0).DistanceTo(after.GetEndPoint(0)) > tolerance
            || before.GetEndPoint(1).DistanceTo(after.GetEndPoint(1)) > tolerance;
    }
}
