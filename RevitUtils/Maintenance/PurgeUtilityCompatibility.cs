using Autodesk.Revit.DB;

namespace RevitUtils.Maintenance;

public static class RevitPurginqHelper
{
    public static IDictionary<int, ElementId> PurgeAndGetValidConstructionTypeIds(Document doc)
    {
        List<BuiltInCategory> purgeBuiltInCategories =
        [
            BuiltInCategory.OST_Roofs,
            BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors,
        ];

        // HashSet<T>(int capacity) доступен начиная с .NET Core 2.0 / .NET Standard 2.0;
        // в .NET Framework 4.7 единственный 1-аргументный конструктор — HashSet<T>(IEqualityComparer<T>),
        // поэтому capacity-форма тут не компилируется. Оставляем дефолтную ёмкость.
        HashSet<ElementId> validTypeIds = new HashSet<ElementId>();
        HashSet<ElementId> invalidTypeIds = new HashSet<ElementId>();

        ElementMulticategoryFilter multiCategoryFilter = new(purgeBuiltInCategories);

        FilteredElementCollector collector = new FilteredElementCollector(doc).WherePasses(multiCategoryFilter);

        foreach (Element element in collector.WhereElementIsNotElementType())
        {
            _ = validTypeIds.Add(element.GetTypeId());
        }

        collector = new FilteredElementCollector(doc).WherePasses(multiCategoryFilter);

        foreach (Element elementType in collector.WhereElementIsElementType())
        {
            if (!validTypeIds.Contains(elementType.Id))
            {
                _ = invalidTypeIds.Add(elementType.Id);
            }
        }

        using (TransactionGroup transactionGroup = new(doc))
        {
            TransactionStatus status = transactionGroup.Start("Purge types");

            foreach (ElementId item in invalidTypeIds)
            {
                if (DocumentValidation.CanDeleteElement(doc, item))
                {
                    using Transaction transaction = new(doc, "DeleteElement type");

                    FailureHandlingOptions failureOptions = transaction.GetFailureHandlingOptions();
                    failureOptions = failureOptions.SetFailuresPreprocessor(null);
                    failureOptions = failureOptions.SetClearAfterRollback(true);
                    transaction.SetFailureHandlingOptions(failureOptions);

                    if (TransactionStatus.Started == transaction.Start())
                    {
                        try
                        {
                            _ = doc.Delete(item);
                            status = transaction.Commit();
                        }
                        finally
                        {
                            if (!transaction.HasEnded())
                            {
                                status = transaction.RollBack();
                            }
                        }
                    }
                }
            }

            status = transactionGroup.Assimilate();
        }

        return (IDictionary<int, ElementId>)validTypeIds;
    }
}
