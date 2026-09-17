using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace AutoDimensionModule.Core;

// Один плоский лог стадий на прогон Execute. Debug DetailLine сюда не входит.
internal static class DimensionRunProfile
{
    private static readonly List<string> Lines = [];
    private static Stopwatch? _total;

    public static void Reset()
    {
        Lines.Clear();
        _total = Stopwatch.StartNew();
    }

    public static T Time<T>(string name, Func<T> run)
    {
        var watch = Stopwatch.StartNew();
        T result = run();
        watch.Stop();
        Lines.Add(name + " " + watch.Elapsed.TotalMilliseconds.ToString("F1") + " мс");
        return result;
    }

    public static void Time(string name, Action run)
    {
        var watch = Stopwatch.StartNew();
        run();
        watch.Stop();
        Lines.Add(name + " " + watch.Elapsed.TotalMilliseconds.ToString("F1") + " мс");
    }

    public static void Note(string text) => Lines.Add(text);

    public static void Write()
    {
        double totalMs = _total is null ? 0 : _total.Elapsed.TotalMilliseconds;
        string message = "Стадии: " + string.Join(" | ", Lines) + " | всего " + totalMs.ToString("F1") + " мс";
        LogManager.ResolveLogger().Write(
            DateTime.Now,
            LogLevel.Information,
            nameof(PlanDimensionCoordinator),
            message,
            null);
        Lines.Clear();
    }
}
