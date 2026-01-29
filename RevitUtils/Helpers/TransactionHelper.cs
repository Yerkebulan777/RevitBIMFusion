using Autodesk.Revit.DB;

namespace RevitUtils.Helpers
{
    public static class TransactionHelper
    {
        public static void CreateTransaction(Document doc, string name, Action action)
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
                    }
                    catch (Exception)
                    {
                        throw;
                    }
                    finally
                    {
                        if (!trx.HasEnded())
                        {
                            _ = trx.RollBack();
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Проверяет, можно ли выполнить транзакцию в документе
        /// </summary>
        public static bool CanCreateTransaction(Document doc)
        {
            return doc != null && doc.IsValidObject && !doc.IsReadOnly && !doc.IsModifiable;
        }



    }
}