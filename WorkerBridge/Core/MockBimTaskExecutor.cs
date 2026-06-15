using Microsoft.Extensions.Logging;

namespace WorkerBridge.Core;

/// <summary>
/// Mock-исполнитель BIM-команд по контракту <c>BimPluginContract.md</c>.
/// </summary>
/// <remarks>
/// <para>
/// Имитирует реалистичную работу: случайная задержка 30-300 секунд
/// и ~20% сбоев с фейковыми сообщениями об ошибках. Используется
/// для локальной отладки протокола без реального запуска Worker-оркестратора.
/// </para>
/// <para>
/// <b>Не предназначен для production:</b> блокирует UI-поток Revit на время
/// задержки. Реальные исполнители (PDF/DWG/NWC-экспорт) должны подменяться
/// через DI без остановки Revit.
/// </para>
/// </remarks>
public sealed class MockBimTaskExecutor(ILoggerFactory loggerFactory)
{
    private const int MinDelayMs = 30_000;
    private const int MaxDelayMs = 300_000;
    private const double FailureRate = 0.2;
    private static readonly string[] FakeErrorMessages = new[]
    {
        "Simulated timeout while exporting",
        "Mock file access error",
        "Test failure: Revit busy",
        "Simulated permission denied",
    };

    private static readonly Random Rng = new();
    private readonly ILogger<MockBimTaskExecutor> _logger =
        loggerFactory.CreateLogger<MockBimTaskExecutor>();

    public ResultFile Execute(TaskFile task, CancellationToken cancellationToken = default)
    {
        if (task is null)
            throw new ArgumentNullException(nameof(task));

        int delayMs = Rng.Next(MinDelayMs, MaxDelayMs + 1);
        _logger.LogInformation(
            "MockBimTaskExecutor: command={Command}, file={File}, delay={DelayMs}ms",
            task.CommandText, task.FilePath, delayMs);

        cancellationToken.WaitHandle.WaitOne(delayMs);
        cancellationToken.ThrowIfCancellationRequested();

        bool fail = Rng.NextDouble() < FailureRate;
        if (fail)
        {
            string err = FakeErrorMessages[Rng.Next(FakeErrorMessages.Length)];
            _logger.LogInformation("Mock outcome: failed ({Error})", err);
            return ResultFile.Failed(err);
        }
        _logger.LogInformation("Mock outcome: done (outputFiles: [])");
        return ResultFile.Done();
    }
}
