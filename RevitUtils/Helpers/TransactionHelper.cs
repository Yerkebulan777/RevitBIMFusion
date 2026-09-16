using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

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

        if (trx.Start(name) != TransactionStatus.Started)
        {
            logger?.LogWarning("Transaction '{Name}' failed to start", name);
            return false;
        }

        try
        {
            action?.Invoke();

            if (trx.Commit() == TransactionStatus.Committed)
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

        if (trx.Start(name) != TransactionStatus.Started)
        {
            throw new InvalidOperationException($"Transaction '{name}' failed to start");
        }

        try
        {
            T result = action();

            if (trx.Commit() == TransactionStatus.Committed)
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

    // WHY: отмена компоненты раскладки — вложенная область внутри TX Auto Dimension, без отката всей команды.
    public static bool TrySubTransaction(Document doc, Func<bool> action, ILogger? logger = null)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        if (!CanCreateTransaction(doc))
        {
            logger?.LogWarning("SubTransaction skipped: document unavailable");
            return false;
        }

        using SubTransaction sub = new(doc);
        if (sub.Start() != TransactionStatus.Started)
        {
            logger?.LogWarning("SubTransaction failed to start");
            return false;
        }

        try
        {
            if (!action())
            {
                if (!sub.HasEnded())
                {
                    _ = sub.RollBack();
                }

                return false;
            }

            if (sub.Commit() == TransactionStatus.Committed)
            {
                return true;
            }

            if (!sub.HasEnded())
            {
                _ = sub.RollBack();
            }

            logger?.LogWarning("SubTransaction commit failed with status {Status}", sub.GetStatus());
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogError(ex, "SubTransaction failed");
            if (!sub.HasEnded())
            {
                _ = sub.RollBack();
            }

            return false;
        }
    }
}
