using Microsoft.Extensions.Logging;
using System.IO;

namespace ClashWorksModule.Core;

/// <summary>Why a report kept the statuses it had.</summary>
internal enum ClashStatusWriteFailure
{
    /// <summary>The file is no longer as it was read: a row is missing, decided elsewhere or rewritten since the import.</summary>
    ReportChanged,

    /// <summary>The report or its lock could not be written.</summary>
    WriteFailed,
}

/// <summary>The rows of one report that take one status: every row or none.</summary>
internal sealed record ClashStatusWrite(ClashStatus Status, (ClashTest Test, ClashIssue Row)[] Rows)
{
    /// <summary>Why the report kept its statuses; null when they are written.</summary>
    public ClashStatusWriteFailure? Failure { get; init; }
}

/// <summary>
/// Writes statuses into a report away from the window thread, so Revit and the window stay free, and hands the outcome to
/// that thread once. <see cref="ClashReportReader.WriteStatus"/> decides whether the file takes a write.
/// </summary>
internal sealed class ClashReportStatusWriter(Action<Action> _post, ILogger _logger)
{
    /// <summary>
    /// Writes in the given order, each on its own, and calls <paramref name="completed"/> on the window thread with every
    /// write and its outcome. A write without rows is handed back as it is. The task ends when that call returns.
    /// </summary>
    public async Task SaveAsync(string reportPath, IReadOnlyList<ClashStatusWrite> writes, Action<IReadOnlyList<ClashStatusWrite>> completed)
    {
        IReadOnlyList<ClashStatusWrite> outcomes = await Task.Run(() => writes.Select(write => Write(reportPath, write)).ToArray()).ConfigureAwait(false);
        var handedOver = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                completed(outcomes);
            }
            finally
            {
                _ = handedOver.TrySetResult(true);
            }
        });
        await handedOver.Task.ConfigureAwait(false);
    }

    private ClashStatusWrite Write(string reportPath, ClashStatusWrite write)
    {
        if (write.Rows.Length == 0)
        {
            return write;
        }

        try
        {
            ClashReportReader.WriteStatus(reportPath, write.Rows, write.Status);
            return write;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            if (ex is InvalidDataException)
            {
                _logger.LogWarning(ex, "Clash report {Path} changed since import: status {Status} not written for {Rows} row(s)",
                    reportPath, write.Status, write.Rows.Length);
                return write with { Failure = ClashStatusWriteFailure.ReportChanged };
            }

            _logger.LogError(ex, "Could not write status {Status} for {Rows} row(s) to clash report {Path}",
                write.Status, write.Rows.Length, reportPath);
            return write with { Failure = ClashStatusWriteFailure.WriteFailed };
        }
    }
}
