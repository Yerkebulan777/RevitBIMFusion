using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class TransactionHelper
{
    public static void CreateTransaction(Document doc, string name, Action action, ILogger? logger = null)
    {
        if (CanCreateTransaction(doc))
        {
            using Transaction trx = new(doc);

            if (TransactionStatus.Started == trx.Start(name))
            {
                try
                {
                    action?.Invoke();
                    _ = trx.Commit();
                    logger?.LogInformation("Transaction '{Name}' committed successfully", name);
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
        }
    }

    /// <summary>Проверяет, можно ли выполнить транзакцию в документе.</summary>
    public static bool CanCreateTransaction(Document doc) => doc != null && doc.IsValidObject;



}
