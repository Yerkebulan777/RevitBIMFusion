using System.Diagnostics;
using System.IO;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

/// <summary>
/// Mock-исполнитель для разработки и тестирования.
/// Не выполняет реальный экспорт — имитирует работу с рандомной задержкой
/// и случайными сбоями. Полезен для отладки WorkerBridge без Revit-проекта.
/// </summary>
public sealed class MockBimTaskExecutor(ILogger<MockBimTaskExecutor> logger) : IBimTaskExecutor
{
    private static readonly Random Rng = new();

    /// <summary>
    /// Вероятность искусственного сбоя (0.0–1.0). По умолчанию 20%.
    /// </summary>
    public double FailureRate { get; init; } = 0.2;

    /// <summary>
    /// Минимальная задержка имитации работы в секундах.
    /// </summary>
    public int MinDelaySeconds { get; init; } = 5;

    /// <summary>
    /// Максимальная задержка имитации работы в секундах.
    /// </summary>
    public int MaxDelaySeconds { get; init; } = 15;

    public ResultFile Execute(UIDocument uidoc, TaskFile task)
    {
        int delay = Rng.Next(MinDelaySeconds, MaxDelaySeconds + 1);
        logger.LogInformation(
            "Mock: running {Command} on {File}, simulating {Delay}s delay",
            task.CommandText, task.FilePath, delay);

        Stopwatch sw = Stopwatch.StartNew();

        try
        {
            Thread.Sleep(delay * 1000);
        }
        catch (ThreadInterruptedException)
        {
            logger.LogWarning("Mock: execution was interrupted");
            return ResultFile.Failed("Mock execution interrupted.");
        }

        sw.Stop();

        if (Rng.NextDouble() < FailureRate)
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
