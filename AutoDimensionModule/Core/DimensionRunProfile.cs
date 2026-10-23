using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Globalization;

namespace AutoDimensionModule.Core;

internal static class DimensionRunProfile
{
    private static readonly List<string> Lines = [];
    private static Stopwatch? _total;

    public static void Reset()
    {
        Lines.Clear();
        _total = Stopwatch.StartNew();
    }

    public static T MeasureDuration<T>(string name, Func<T> run)
    {
        var watch = Stopwatch.StartNew();
        T result = run();
        watch.Stop();
        Lines.Add(name + " " + watch.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + " мс");
        return result;
    }

    public static void MeasureDuration(string name, Action run) => _ = MeasureDuration(name, () =>
    {
        run();
        return 0;
    });

    public static void AddEntry(string text) => Lines.Add(text);

    public static void WriteSummary()
    {
        double totalMs = _total is null ? 0 : _total.Elapsed.TotalMilliseconds;
        string message = "## Время выполнения\n" + string.Join("\n", Lines) + "\nВсего: " + totalMs.ToString("F1", CultureInfo.InvariantCulture) + " мс";
        LogManager.ResolveLogger().Write(
            DateTime.Now,
            LogLevel.Information,
            nameof(PlanDimensionCoordinator),
            message,
            null);
        Lines.Clear();
    }
}
