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
    // Сторона цветной линии на снимке не читается. Штрих от середины — по Perpendicular,
    // от измеряемой грани к размерной линии.
    private const double DirectionMarkMm = 50;
    private static int _nextId = 1;
    private static bool _continues;
    private static readonly List<StageBatch> _batches = [];
    private static readonly List<string> _log = [];
    private static readonly Dictionary<int, DimLine> _last = [];
    private static HashSet<int> _previousIds = [];
    private static readonly Dictionary<int, long> _lastDetail = [];
    private static readonly Regex TraceToken = new(@"#(\d+)", RegexOptions.CultureInvariant);
    // Расшифровка веса: один хост — одна строка (блок «Веса» в начале лога).
    private static readonly HashSet<string> _weightNotes = [];

    private readonly record struct StageBatch(string Style, DimLine[] Lines);

    internal static int NextId() => _nextId++;

    internal static void Reset()
    {
        _nextId = 1;
        _continues = false;
        _batches.Clear();
        _log.Clear();
        _last.Clear();
        _previousIds = [];
        _lastDetail.Clear();
        _weightNotes.Clear();
    }

    internal static void Snap(string style, IReadOnlyList<DimLine> lines)
        => _batches.Add(new StageBatch(style, lines.ToArray()));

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

    internal static void NoteDimension(int traceId, long dimensionId)
    {
        if (traceId != 0)
        {
            _log.Add("#" + traceId + " dimension=" + dimensionId);
        }
    }

    internal static void Draw(Document doc, ViewPlan view, IReadOnlyList<DimLine> witnesses)
    {
        DimLineStyles.EnsureAll(doc);

        foreach (StageBatch batch in _batches)
        {
            DebugLineHelper.PlanDebugLineAppearance appearance = StageAppearance(view, batch.Style);
            var seen = new HashSet<int>();
            foreach (DimLine line in batch.Lines)
            {
                if (line.TraceId == 0)
                {
                    continue;
                }

                _ = seen.Add(line.TraceId);
                Line? geometry = GeometryOf(line, batch.Style);
                ElementId? detailId = null;
                if (geometry is not null)
                {
                    OverrideGraphicSettings paint = Paint(line.Weight);
                    detailId = DebugLineHelper.TryDraw(doc, view, geometry, paint, appearance.LineStyle);
                    DrawDirectionMark(doc, view, geometry, line, paint, appearance.LineStyle);
                }

                string detail = " nodraw";
                if (detailId is not null)
                {
                    long raw = ElementIdHelper.GetRaw(detailId);
                    _lastDetail[line.TraceId] = raw;
                    detail = " detail=" + raw;
                }

                _log.Add(Format(line, batch.Style, Change(line)) + detail);
                NoteWeight(doc, view, line);
                _last[line.TraceId] = line;
            }

            if (_continues)
            {
                foreach (int id in _previousIds)
                {
                    if (!seen.Contains(id))
                    {
                        _log.Add(Format(_last[id], batch.Style, " drop"));
                    }
                }
            }

            _previousIds = seen;
            // Периметр и комнаты — разные множества линий. После Perim комнаты не «сняты».
            // Шаги комнат идут в порядке настроек, поэтому последний шаг заранее не известен.
            _continues = batch.Style != DimLineStyles.Perim;
            HideStage(view, appearance);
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
        XYZ normal = line.Perpendicular;
        if (normal.IsZeroLength())
        {
            return;
        }

        XYZ middle = (geometry.GetEndPoint(0) + geometry.GetEndPoint(1)) * 0.5;
        XYZ tip = middle + (normal.Normalize() * UnitManager.MmToFoot(DirectionMarkMm));
        _ = DebugLineHelper.TryDraw(doc, view, Line.CreateBound(middle, tip), paint, lineStyle);
    }

    private static Line? GeometryOf(DimLine line, string style)
        => style is DimLineStyles.Contour or DimLineStyles.Perim
            ? line.Geometry
            : line.TryToLine(PlanDimensionSettings.CutZ);

    private static string Format(DimLine line, string style, string change)
        => "#" + line.TraceId + " " + style + change + " "
            + DimLineLogText.Pose(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);

    private static string Change(DimLine line)
    {
        if (!_last.TryGetValue(line.TraceId, out DimLine? previous))
        {
            string born = line.TraceFrom.Count == 0
                ? " +"
                : " " + string.Join("+", line.TraceFrom.Select(static id => "#" + id)) + "→";
            return born + " " + Facts(line);
        }

        string delta = Delta(previous, line);
        return delta.Length == 0 ? string.Empty : " " + delta;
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
