using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

/// <summary>
/// Mock-исполнитель для разработки и тестирования.
/// Не выполняет реальный экспорт — имитирует работу с рандомной задержкой
/// и случайными сбоями. Полезен для отладки WorkerBridge без Revit-проекта.
/// </summary>
/// <remarks>
/// <para>
/// <b>Thread-safety:</b> uses <see cref="Random.Shared"/> (.NET 6+) on modern
/// targets. On .NET Framework 4.7 (R19) — falls back to a lock-guarded local
/// <see cref="Random"/> instance, because <see cref="System.Random"/> is not
/// thread-safe and Worker may execute multiple tasks in parallel.
/// </para>
/// <para>
/// <b>UI-freeze:</b> the simulated <c>Thread.Sleep</c> is gated to
/// <c>#if DEBUG</c> only. Release builds (R25/R26 headless) return immediately
/// without delay so the UI thread is never blocked in production.
/// </para>
/// </remarks>
public sealed class MockBimTaskExecutor(ILogger<MockBimTaskExecutor> logger) : IBimTaskExecutor
{
    /// <summary>
    /// Вероятность искусственного сбоя (0.0–1.0). По умолчанию 20%.
    /// </summary>
    public double FailureRate { get; init; } = 0.2;

    /// <summary>
    /// Минимальная задержка имитации работы в секундах. Применяется только в DEBUG.
    /// </summary>
    public int MinDelaySeconds { get; init; } = 5;

    /// <summary>
    /// Максимальная задержка имитации работы в секундах. Применяется только в DEBUG.
    /// </summary>
    public int MaxDelaySeconds { get; init; } = 15;

#if NET5_0_OR_GREATER
    // .NET 6+: thread-safe shared RNG. Available on R25 (net8.0-windows) and R26.
    private static int NextRandomInt(int minInclusive, int maxExclusive) =>
        Random.Shared.Next(minInclusive, maxExclusive);

    private static double NextRandomDouble() => Random.Shared.NextDouble();
#else
    // .NET Framework 4.7 (R19): Random.Shared is unavailable. Use a lock-guarded
    // static instance to keep the code path the same while staying thread-safe.
    private static readonly Random _legacyRng = new();
    private static readonly object _legacyRngLock = new();

    private static int NextRandomInt(int minInclusive, int maxExclusive)
    {
        lock (_legacyRngLock)
        {
            return _legacyRng.Next(minInclusive, maxExclusive);
        }
    }

    private static double NextRandomDouble()
    {
        lock (_legacyRngLock)
        {
            return _legacyRng.NextDouble();
        }
    }
#endif

    public ResultFile Execute(UIApplication application, TaskFile task)
    {
        int delay = NextRandomInt(MinDelaySeconds, MaxDelaySeconds + 1);
        logger.LogInformation(
            "Mock: running {Command} on {File}, simulating {Delay}s delay",
            task.CommandText, task.FilePath, delay);

        var sw = Stopwatch.StartNew();

#if DEBUG
        try
        {
            Thread.Sleep(delay * 1000);
        }
        catch (ThreadInterruptedException)
        {
            logger.LogWarning("Mock: execution was interrupted");
            return ResultFile.Failed("Mock execution interrupted.");
        }
#else
        // Release: skip the simulated delay to keep the UI thread responsive.
        // The Stopwatch is still useful for accurate log timing on the no-op path.
        _ = delay;
#endif

        sw.Stop();

        if (NextRandomDouble() < FailureRate)
        {
            logger.LogWarning("Mock: simulated failure for {Command} after {Elapsed}s",
                task.CommandText, sw.Elapsed.TotalSeconds.ToString("F1"));
            return ResultFile.Failed($"Mock: simulated failure for {task.CommandText}.");
        }

        logger.LogInformation("Mock: completed {Command} in {Elapsed}s",
            task.CommandText, sw.Elapsed.TotalSeconds.ToString("F1"));

        string mockOutput = Path.Combine(
            Path.GetTempPath(),
            $"mock_{task.CommandText}_{DateTime.Now:yyyyMMddHHmmss}.txt");
        File.WriteAllText(mockOutput, $"Mock output for {task.CommandText}");

        return ResultFile.Done([mockOutput]);
    }
}
