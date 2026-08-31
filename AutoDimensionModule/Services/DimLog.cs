using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Лог-механика сбора границ: RoomLabel для ERR/WRN привязки, немедленные ERR/WRN и пер-кривые
// DBG-накопления (bound / invisible-bound) — по одной строке на комнату. Счётчиков и сводок нет.
internal sealed class DimLog(ILogger? logger)
{
    public ILogger? Logger => logger;

    // Пер-кривые накопления нужны только под Debug: с выключенным Debug горячий цикл
    // не аллоцирует строки, которые не будут написаны.
    public bool DebugEnabled { get; } = logger?.IsEnabled(LogLevel.Debug) ?? false;

    public static string FormatRoomNumber(Room room)
    {
        string number = room.Number;
        return "Room " + (string.IsNullOrWhiteSpace(number) ? room.Id.ToString() : number);
    }

    public static string FormatRoomNumber(RoomRef room) =>
        "Room " + (string.IsNullOrWhiteSpace(room.Number) ? room.Id.ToString() : room.Number);

    // Метка текущей комнаты — для ERR/WRN привязки.
    public string RoomLabel { get; private set; } = "";

    private readonly HashSet<ElementId> _missingBoundaryReported = [];
    private readonly HashSet<string> _unrecognizedGroups = new(StringComparer.Ordinal);
    private readonly List<InvisibleBoundLog.Hit> _invisibleHits = [];
    private readonly List<string> _boundHits = [];

    // Кривые веса Invisible копятся до конца комнаты — одна DBG-строка, уникальные id.
    // Вызов — только под DebugEnabled (guard в RoomBoundaryCollector.ResolveWeight).
    public void InvisibleWeight(ElementId elementId, string reason, int widthMm, string? group) =>
        _invisibleHits.Add(new InvisibleBoundLog.Hit(ElementIdHelper.GetRaw(elementId), reason, widthMm, group));

    // Валидный ElementId не резолвится в элемент документа (связанный файл / удалён) — WRN
    // один раз на элемент прогона.
    public void MissingBoundaryElement(ElementId elementId)
    {
        if (_missingBoundaryReported.Add(elementId))
        {
            logger?.LogWarning("boundary-element {Room}: id {ElementId} missing", RoomLabel, elementId);
        }
    }

    // Кривая контура длиннее BoundaryNoIdSkipMaxMm без ElementId (плановый пробник не нашёл видимый
    // элемент периметральных категорий) — ERR: линия уходит в Invisible без привязки.
    public void NoId(double lengthMm) => logger?.LogError("boundary-id {Room}: {LengthMm} mm no element", RoomLabel, (int)lengthMm);

    // Привязка сработала (плановый пробник 2.5): строка `bound …` на комнату — только под Debug.
    public void BoundFound(ElementId elementId, double lengthMm)
    {
        if (DebugEnabled)
        {
            _boundHits.Add($"{ElementIdHelper.GetRaw(elementId)} ({(int)lengthMm} mm plan)");
        }
    }

    // Нераспознанная группа модели — WRN один раз на группу прогона.
    public void UnrecognizedGroup(string group)
    {
        if (_unrecognizedGroups.Add(group))
        {
            logger?.LogWarning("Unrecognized model group: {Group}", group);
        }
    }

    public void BeginRoom(Room room)
    {
        FlushPendingRoom();
        RoomLabel = FormatRoomNumber(room);
    }

    // Хвост последней комнаты — из оркестратора после сбора всех комнат.
    public void Flush() => FlushPendingRoom();

    // bound/invisible-bound пишутся при смене комнаты и в конце прогона — пока RoomLabel
    // ещё указывает на комнату, которой принадлежат накопления.
    private void FlushPendingRoom()
    {
        if (DebugEnabled && _boundHits.Count > 0)
        {
            string hits = string.Join(", ", _boundHits);
            logger?.LogDebug("bound {Room}: {HasIntersection}", RoomLabel, hits);
        }

        _boundHits.Clear();

        if (_invisibleHits.Count > 0)
        {
            string summary = InvisibleBoundLog.Summarize(_invisibleHits);
            logger?.LogDebug("invisible-bound {Room}: {Summary}", RoomLabel, summary);
            _invisibleHits.Clear();
        }
    }
}
