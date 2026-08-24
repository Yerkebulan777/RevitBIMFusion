using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;
using System.Text;

namespace AutoDimensionModule.Services;

// Единственный владелец лог-механики конвейера: сырой ILogger (для внешних helper'ов RevitUtils),
// счётчики сводок и блок Per-room pipeline. Алгоритм дергает однострочные инкременты,
// Flush пишет сводки стадии 02 (finish + local merge) разом в конце сбора границ.
internal sealed class DimLog(ILogger? logger)
{
    public ILogger? Logger => logger;

    // Пер-кривые накопления (bound:/invisible-bound/Per-room блок) нужны только под Debug:
    // с выключенным Debug горячий цикл сбора границ не платит за строки, которые не будут написаны.
    public bool DebugEnabled { get; } = logger?.IsEnabled(LogLevel.Debug) ?? false;

    public static string FormatRoomNumber(Room room)
    {
        string number = room.Number;
        return "Room " + (string.IsNullOrWhiteSpace(number) ? room.Id.ToString() : number);
    }

    // Метка текущей комнаты — для ERR/WRN привязки.
    public string RoomLabel { get; private set; } = "";

    private int _segments, _noId, _shortCulled, _sphereResolved;
    private int _contourGaps;
    private double _maxGapMm;
    private int _gapInserted, _gapCorners, _gapCollinear;
    private int _finishBridges;
    private int _ifcClosed, _ifcOpen, _ifcEmpty;
    private int _finishTotal, _localTotal;
    private readonly HashSet<string> _unrecognizedGroups = new(StringComparer.Ordinal);
    private readonly HashSet<ElementId> _missingBoundaryReported = [];

    // Per-room блок: снимок счётчиков на BeginRoom → дельты на FinishRoom.
    private readonly StringBuilder _passes = new();
    private readonly List<InvisibleBoundLog.Hit> _invisibleHits = [];
    private readonly List<string> _boundHits = [];

    public void ShortCulled() => _shortCulled++;

    // Кривые веса Invisible копятся до конца комнаты — одна DBG-строка, уникальные id.
    // Вызов — только под DebugEnabled (guard в RoomBoundaryCollector.ResolveWeight).
    public void InvisibleWeight(ElementId elementId, string reason, int widthMm, string? group) =>
        _invisibleHits.Add(new InvisibleBoundLog.Hit(TopologyXyz.GetRawElementId(elementId), reason, widthMm, group));

    // Валидный ElementId не резолвится в элемент документа (связанный файл / удалён) — WRN
    // один раз на элемент прогона (дедуп здесь, а не в hint-кэше — кэш ленивый под Debug).
    public void MissingBoundaryElement(ElementId elementId)
    {
        if (_missingBoundaryReported.Add(elementId))
        {
            logger?.LogWarning("boundary-element {Room}: id {ElementId} missing", RoomLabel, elementId);
        }
    }

    // Кривая контура длиннее BoundaryNoIdSkipMaxMm без ElementId (шар не пересёк видимый
    // элемент периметральных категорий) — ERR: линия уходит в Invisible без привязки.
    public void NoId(double lengthMm)
    {
        _noId++;
        logger?.LogError("boundary-id {Room}: {LengthMm} mm no element", RoomLabel, (int)lengthMm);
    }

    // Привязка сработала (шар 2.5): счётчик сводки и строка `bound:` в Per-room pipeline.
    public void BoundFound(ElementId elementId, double lengthMm)
    {
        _sphereResolved++;

        if (DebugEnabled)
        {
            _boundHits.Add($"{TopologyXyz.GetRawElementId(elementId)} ({(int)lengthMm} mm sphere)");
        }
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
    }

    public void FinishRoom(int segments, int finish, int local, bool emptyIfc, bool openIfc)
    {
        _segments += segments;
        _finishTotal += finish;
        _localTotal += local;

        if (!DebugEnabled)
        {
            return;
        }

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
            .Append(" → ").Append(finish)
            .Append(" finish → ").Append(local)
            .AppendLine(" merged (02)");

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

    // finish/local копятся в FinishRoom — параметров нет, список finish-линий не нужен.
    public void Flush()
    {
        // IFC-сводка объединяет счётчики замкнутости петель и закрытия разрывов — одна строка.
        if (_ifcClosed + _ifcOpen + _ifcEmpty + _gapInserted + _gapCorners + _gapCollinear > 0)
        {
            logger?.LogDebug(
                "IFC: closed {Closed}, open {Open}, empty {Empty}; gaps {Inserted}/{Corners}/{Collinear}",
                _ifcClosed,
                _ifcOpen,
                _ifcEmpty,
                _gapInserted,
                _gapCorners,
                _gapCollinear);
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
            "room-boundaries: {Raw}→{Finish}→{Local}; no-id {NoId}, sphere {Sphere}, short {ShortCulled}, gaps {Gaps} (max {MaxGap} mm)",
            _segments,
            _finishTotal,
            _localTotal,
            _noId,
            _sphereResolved,
            _shortCulled,
            _contourGaps,
            (int)Math.Round(_maxGapMm));
    }
}
