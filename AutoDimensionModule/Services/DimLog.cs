using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;

namespace AutoDimensionModule.Services;

// Единственный владелец лог-механики конвейера: сырой ILogger (для внешних helper'ов RevitUtils),
// счётчики сводок и блок Per-room pipeline. Алгоритм дергает однострочные инкременты,
// Flush пишет сводки стадии 02 (finish + local merge) разом в конце сбора границ.
internal sealed class DimLog(ILogger? logger)
{
    public ILogger? Logger => logger;

    public static string FormatRoomNumber(Room room)
    {
        string number = room.Number;
        return "Room " + (string.IsNullOrWhiteSpace(number) ? room.Id.ToString() : number);
    }

    // Метка текущей комнаты — для WRN глубоко в ray-fallback.
    public string RoomLabel { get; private set; } = "";

    private int _segments, _noId, _shortCulled, _rayResolved, _rayInverted;
    private int _contourGaps;
    private double _maxGapMm;
    private int _gapInserted, _gapCorners, _gapCollinear;
    private int _finishBridges;
    private int _ifcClosed, _ifcOpen, _ifcEmpty;
    private readonly HashSet<string> _unrecognizedGroups = new(StringComparer.Ordinal);

    // Per-room блок: снимок счётчиков на BeginRoom → дельты на FinishRoom.
    private readonly StringBuilder _passes = new();
    private readonly List<InvisibleBoundLog.Hit> _invisibleHits = [];
    private readonly List<string> _boundHits = [];
    private int _roomNoId;

    public void ShortCulled() => _shortCulled++;

    // Кривые веса Invisible копятся до конца комнаты — одна DBG-строка, уникальные id.
    public void InvisibleWeight(ElementId elementId, string reason, int widthMm, string? group) =>
        _invisibleHits.Add(new InvisibleBoundLog.Hit(TopologyXyz.GetRawElementId(elementId), reason, widthMm, group));

    // Валидный ElementId не резолвится в элемент документа (связанный файл / удалён) — WRN.
    public void MissingBoundaryElement(ElementId elementId) =>
        logger?.LogWarning("boundary-element {Room}: id={ElementId} not found in document", RoomLabel, elementId);

    // Кривая контура длиннее BoundaryNoIdSkipMaxMm без ElementId (сопоставление и луч
    // промахнулись) — ERR: линия уходит в Invisible без привязки к элементу.
    public void NoId(double lengthMm, XYZ midpoint)
    {
        _noId++;
        logger?.LogError(
            "boundary-id {Room}: curve {LengthMm} mm at ({Xm} mm; {Ym} mm) has no element id",
            RoomLabel,
            (int)lengthMm,
            (int)UnitManager.FootToWholeMm(midpoint.X),
            (int)UnitManager.FootToWholeMm(midpoint.Y));
    }

    // XY (только ≤ BoundaryNoIdSkipMaxMm) или луч нашли ElementId — INF, чтобы в логе
    // было видно, что привязка сработала, а не тихо пропустила кривую.
    public void BoundFound(ElementId elementId, double lengthMm, XYZ midpoint, string source)
    {
        if (source.StartsWith("ray", StringComparison.Ordinal))
        {
            _rayResolved++;
            if (source == "ray-inverted")
            {
                _rayInverted++;
            }
        }

        int length = (int)lengthMm;
        logger?.LogInformation(
            "boundary-id {Room}: curve {LengthMm} mm at ({Xm} mm; {Ym} mm) via {Source} id={ElementId}",
            RoomLabel,
            length,
            (int)UnitManager.FootToWholeMm(midpoint.X),
            (int)UnitManager.FootToWholeMm(midpoint.Y),
            source,
            elementId);

        _boundHits.Add($"{TopologyXyz.GetRawElementId(elementId)} ({length} mm {source})");
    }

    public void IfcClosed() => _ifcClosed++;
    public void IfcOpen() => _ifcOpen++;
    public void IfcEmpty() => _ifcEmpty++;
    public void UnrecognizedGroup(string group) => _unrecognizedGroups.Add(group);

    public void ContourGap(double gapMm)
    {
        _contourGaps++;
        _maxGapMm = Math.Max(_maxGapMm, gapMm);
    }

    public void IfcGaps(int inserted, int corners, int collinear)
    {
        _gapInserted += inserted;
        _gapCorners += corners;
        _gapCollinear += collinear;
    }

    public void FinishClosure(int bridges) => _finishBridges += bridges;

    public void BeginRoom(Room room)
    {
        RoomLabel = FormatRoomNumber(room);
        _invisibleHits.Clear();
        _boundHits.Clear();
        _roomNoId = _noId;
    }

    public void FinishRoom(int segments, int finish, int local, bool emptyIfc, bool openIfc)
    {
        _segments += segments;

        if (_passes.Length > 0)
        {
            _ = _passes.AppendLine();
        }

        _ = _passes.AppendLine();
        _ = _passes.Append("  ").Append(RoomLabel).AppendLine();

        if (emptyIfc)
        {
            FlushInvisibleBound();
            _ = _passes.AppendLine("    no IFC contour");
            return;
        }

        if (openIfc)
        {
            _ = _passes.AppendLine("    open IFC loop");
        }

        _ = _passes.Append("    ").Append(segments)
            .Append(" segments → ").Append(finish)
            .Append(" finish lines (02) → ").Append(local)
            .AppendLine(" after local merge");

        int noId = _noId - _roomNoId;
        if (noId > 0)
        {
            _ = _passes.Append("    missing element id: ").Append(noId).AppendLine();
        }

        if (_boundHits.Count > 0)
        {
            _ = _passes.Append("    bound: ").Append(string.Join(", ", _boundHits)).AppendLine();
        }

        FlushInvisibleBound();
    }

    private void FlushInvisibleBound()
    {
        if (_invisibleHits.Count == 0)
        {
            return;
        }

        string summary = InvisibleBoundLog.Summarize(_invisibleHits);
        logger?.LogDebug("invisible-bound {Room}: {Summary}", RoomLabel, summary);
        _invisibleHits.Clear();
    }

    public void Flush(int finishCount, int localCount)
    {
        if (_ifcClosed + _ifcOpen + _ifcEmpty > 0)
        {
            logger?.LogDebug("IFC: closed {Closed}, open {Open}, no contour {Empty}", _ifcClosed, _ifcOpen, _ifcEmpty);
        }

        if (_gapInserted > 0 || _gapCorners > 0 || _gapCollinear > 0)
        {
            logger?.LogDebug("IFC gaps: inserted {Inserted}, corners {Corners}, collinear {Collinear}",
                _gapInserted, _gapCorners, _gapCollinear);
        }

        if (_finishBridges > 0)
        {
            logger?.LogDebug("finish-closure (02): {Bridges} gaps bridged", _finishBridges);
        }

        if (_passes.Length > 0)
        {
            logger?.LogDebug("Per-room pipeline:{Passes}", _passes);
        }

        if (_unrecognizedGroups.Count > 0)
        {
            string groups = string.Join(", ", _unrecognizedGroups.OrderBy(static group => group));
            logger?.LogWarning("Unrecognized model group ({Count}): {Groups}", _unrecognizedGroups.Count, groups);
        }

        logger?.LogDebug(
            "room-boundaries: {Raw} segments → {Finish} finish (02) → {Local} local merge (02); no id {NoId}; ray {Ray} (inverted {Inverted}); short <{MinMm} mm {ShortCulled}; contour gaps {Gaps} (max {MaxGapMm} mm)",
            _segments,
            finishCount,
            localCount,
            _noId,
            _rayResolved,
            _rayInverted,
            (int)DimensionThresholds.PreMergeMinSegmentLengthMm,
            _shortCulled,
            _contourGaps,
            (int)Math.Round(_maxGapMm));
    }
}
