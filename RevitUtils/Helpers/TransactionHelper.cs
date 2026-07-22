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
                logger?.LogInformation("Transaction '{Name}' committed successfully", name);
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

    /// <summary>Проверяет, можно ли выполнить транзакцию в документе.</summary>
    public static bool CanCreateTransaction(Document doc) => doc is not null && doc.IsValidObject;
}
