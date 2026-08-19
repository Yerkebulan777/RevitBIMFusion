using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using System.Text;

namespace AutoDimensionModule.Services;

// Единственный владелец лог-механики конвейера: сырой ILogger (для внешних helper'ов RevitUtils),
// счётчики сводок и блок Per-room pipeline. Алгоритм дергает однострочные инкременты,
// Flush пишет сводки стадий 02-03 разом в конце сбора границ.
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

    public void Info(string message) => logger?.LogInformation(message);
    public void Info(string message, params object?[] args) => logger?.LogInformation(message, args);
    public void Dbg(string message) => logger?.LogDebug(message);
    public void Dbg(string message, params object?[] args) => logger?.LogDebug(message, args);
    public void Warn(string message, params object?[] args) => logger?.LogWarning(message, args);

    private int _segments, _noId, _shortCulled, _invisibleCulled, _rayResolved, _rayInverted, _prevInherited;
    private int _contourGaps;
    private double _maxGapMm;
    private int _gapInserted, _gapCorners, _gapCollinear;
    private int _finishBridges, _finishCornerEnds;
    private int _cornerHits, _cornerStubs;
    private int _ifcClosed, _ifcOpen, _ifcEmpty;
    private readonly HashSet<string> _unrecognizedGroups = new(StringComparer.Ordinal);

    // Per-room блок: снимок счётчиков на BeginRoom → дельты на FinishRoom.
    private readonly StringBuilder _passes = new();
    private readonly List<InvisibleBoundLog.Hit> _invisibleHits = [];
    private int _roomNoId, _roomCornerHits, _roomCornerStubs;

    public void NoId() => _noId++;
    public void ShortCulled() => _shortCulled++;
    public void InvisibleDropped() => _invisibleCulled++;

    // Кривые веса Invisible копятся до конца комнаты — одна DBG-строка, уникальные id.
    public void InvisibleWeight(ElementId elementId, string reason, int widthMm, string? group) =>
        _invisibleHits.Add(new InvisibleBoundLog.Hit(TopologyXyz.GetRawElementId(elementId), reason, widthMm, group));

    // Валидный ElementId не резолвится в элемент документа (связанный файл / удалён) — WRN.
    public void MissingBoundaryElement(ElementId elementId) =>
        Warn("boundary-element {Room}: id={ElementId} not found in document", RoomLabel, elementId);
    public void RayResolved() => _rayResolved++;
    public void RayInverted() => _rayInverted++;
    public void PrevInherited() => _prevInherited++;
    public void CornerExtended() => _cornerHits++;
    public void CornerStubDropped() => _cornerStubs++;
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

    public void FinishClosure(int bridges, int cornerEnds)
    {
        _finishBridges += bridges;
        _finishCornerEnds += cornerEnds;
    }

    public void BeginRoom(Room room)
    {
        RoomLabel = FormatRoomNumber(room);
        _invisibleHits.Clear();
        _roomNoId = _noId;
        _roomCornerHits = _cornerHits;
        _roomCornerStubs = _cornerStubs;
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

        int cornerHits = _cornerHits - _roomCornerHits;
        int cornerStubs = _cornerStubs - _roomCornerStubs;
        if (cornerHits > 0 || cornerStubs > 0)
        {
            _ = _passes.Append("    corners: ").Append(cornerHits)
                .Append(" ends extended, ").Append(cornerStubs)
                .AppendLine(" stubs dropped");
        }

        int noId = _noId - _roomNoId;
        if (noId > 0)
        {
            _ = _passes.Append("    missing element id: ").Append(noId).AppendLine();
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
        Dbg("invisible-bound {Room}: {Summary}", RoomLabel, summary);
        _invisibleHits.Clear();
    }

    public void Flush(int finishCount, int localCount)
    {
        if (_ifcClosed + _ifcOpen + _ifcEmpty > 0)
        {
            Dbg("IFC: closed {Closed}, open {Open}, no contour {Empty}", _ifcClosed, _ifcOpen, _ifcEmpty);
        }

        if (_gapInserted > 0 || _gapCorners > 0 || _gapCollinear > 0)
        {
            Dbg("IFC gaps: inserted {Inserted}, corners {Corners}, collinear {Collinear}",
                _gapInserted, _gapCorners, _gapCollinear);
        }

        if (_finishBridges > 0 || _finishCornerEnds > 0)
        {
            Dbg("finish-closure (02): {Bridges} gaps bridged, {Ends} ends extended",
                _finishBridges, _finishCornerEnds);
        }

        if (_passes.Length > 0)
        {
            Dbg("Per-room pipeline:{Passes}", _passes);
        }

        if (_cornerHits > 0 || _cornerStubs > 0)
        {
            Dbg("room-corners: {Hits} ends extended, {Stubs} stubs dropped", _cornerHits, _cornerStubs);
        }

        if (_unrecognizedGroups.Count > 0)
        {
            string groups = string.Join(", ", _unrecognizedGroups.OrderBy(static group => group));
            Warn("Unrecognized model group ({Count}): {Groups}", _unrecognizedGroups.Count, groups);
        }

        Dbg(
            "room-boundaries: {Raw} segments → {Finish} finish (02) → {Local} local merge (03); no id {NoId}; ray {Ray} (inverted {Inverted}); prev {Prev}; short <{MinMm} mm {ShortCulled}; invisible {InvisibleCulled}; contour gaps {Gaps} (max {MaxGapMm} mm)",
            _segments,
            finishCount,
            localCount,
            _noId,
            _rayResolved,
            _rayInverted,
            _prevInherited,
            (int)DimensionThresholds.PreMergeMinSegmentLengthMm,
            _shortCulled,
            _invisibleCulled,
            _contourGaps,
            (int)Math.Round(_maxGapMm));
    }
}
