using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

public static class TransactionHelper
{
    public static bool CreateTransaction(Document doc, string name, Action action, ILogger? logger = null, bool rollbackOnError = false)
    {
        if (!CanCreateTransaction(doc))
        {
            logger?.LogWarning("Transaction '{Name}' skipped: document unavailable", name);
            return false;
        }

        using Transaction trx = new(doc);
        FailurePreprocessor preprocessor = AttachFailureLogging(trx, rollbackOnError);

        if (trx.Start(name) != TransactionStatus.Started)
        {
            logger?.LogWarning("Transaction '{Name}' failed to start", name);
            return false;
        }

        try
        {
            action?.Invoke();

            TransactionStatus status = trx.Commit();
            LogFailures(preprocessor, logger);
            if (status == TransactionStatus.Committed)
            {
                return true;
            }

            logger?.LogWarning("Transaction '{Name}' commit failed with status {Status}", name, trx.GetStatus());
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogError(ex, "Transaction '{Name}' failed", name);
            throw;
        }
        finally
        {
            if (!trx.HasEnded())
            {
                _ = trx.RollBack();
                logger?.LogWarning("Transaction '{Name}' rolled back", name);
            }
        }
    }

    public static T CreateTransaction<T>(Document doc, string name, Func<T> action, ILogger? logger = null, bool rollbackOnError = false)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        if (!CanCreateTransaction(doc))
        {
            throw new InvalidOperationException($"Transaction '{name}' skipped: document unavailable");
        }

        using Transaction trx = new(doc);
        FailurePreprocessor preprocessor = AttachFailureLogging(trx, rollbackOnError);

        if (trx.Start(name) != TransactionStatus.Started)
        {
            throw new InvalidOperationException($"Transaction '{name}' failed to start");
        }

        try
        {
            T result = action();

            TransactionStatus status = trx.Commit();
            LogFailures(preprocessor, logger);
            if (status == TransactionStatus.Committed)
            {
                return result;
            }

            throw new InvalidOperationException($"Transaction '{name}' commit failed with status {trx.GetStatus()}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogError(ex, "Transaction '{Name}' failed", name);
            throw;
        }
        finally
        {
            if (!trx.HasEnded())
            {
                _ = trx.RollBack();
                logger?.LogWarning("Transaction '{Name}' rolled back", name);
            }
        }
    }

    public static bool CanCreateTransaction(Document doc) => doc is not null && doc.IsValidObject;

    public static bool TryTransactionGroup(Document doc, string name, Func<bool> action, ILogger? logger = null)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        if (!CanCreateTransaction(doc))
        {
            logger?.LogWarning("TransactionGroup '{Name}' skipped: document unavailable", name);
            return false;
        }

        using TransactionGroup group = new(doc, name);
        if (group.Start() != TransactionStatus.Started)
        {
            logger?.LogWarning("TransactionGroup '{Name}' failed to start", name);
            return false;
        }

        try
        {
            if (!action())
            {
                if (!group.HasEnded())
                {
                    _ = group.RollBack();
                }

                return false;
            }

            if (group.Assimilate() == TransactionStatus.Committed)
            {
                return true;
            }

            if (!group.HasEnded())
            {
                _ = group.RollBack();
            }

            logger?.LogWarning("TransactionGroup '{Name}' assimilate failed with status {Status}", name, group.GetStatus());
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogError(ex, "TransactionGroup '{Name}' failed", name);
            if (!group.HasEnded())
            {
                _ = group.RollBack();
            }

            throw;
        }
    }

    private static FailurePreprocessor AttachFailureLogging(Transaction transaction, bool rollbackOnError) =>
        FailureService.SetTransactionFailureOptions(transaction, resolveFailures: false, forcedModalHandling: false, rollbackOnError);

    private static void LogFailures(FailurePreprocessor preprocessor, ILogger? logger)
    {
        if (string.IsNullOrWhiteSpace(preprocessor.Output))
        {
            return;
        }

        ILogger log = logger ?? CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(TransactionHelper));
        log.LogWarning("{Failures}", preprocessor.Output.TrimEnd());
    }
}
