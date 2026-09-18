using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

public static class TransactionHelper
{
    /// <summary>Выполняет action в транзакции. Возвращает false, если транзакция не стартовала или commit не прошёл.</summary>
    public static bool CreateTransaction(Document doc, string name, Action action, ILogger? logger = null)
    {
        if (!CanCreateTransaction(doc))
        {
            logger?.LogWarning("Transaction '{Name}' skipped: document unavailable", name);
            return false;
        }

        using Transaction trx = new(doc);
        FailurePreprocessor preprocessor = AttachFailureLogging(trx);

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

    /// <summary>Выполняет action в транзакции и возвращает его результат. Бросает, если транзакция не стартовала или commit не прошёл.</summary>
    public static T CreateTransaction<T>(Document doc, string name, Func<T> action, ILogger? logger = null)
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
        FailurePreprocessor preprocessor = AttachFailureLogging(trx);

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

    /// <summary>Проверяет, можно ли выполнить транзакцию в документе.</summary>
    public static bool CanCreateTransaction(Document doc) => doc is not null && doc.IsValidObject;

    // WHY: Create и Apply — разные TX, чтобы greedy-поиск шёл без открытой транзакции;
    // группа даёт один undo и откат Create при сбое Apply.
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

    private static FailurePreprocessor AttachFailureLogging(Transaction transaction) =>
        FailureService.SetTransactionFailureOptions(transaction, resolveFailures: false, forcedModalHandling: false);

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
