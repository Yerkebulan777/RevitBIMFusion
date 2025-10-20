using Autodesk.Revit.DB;

namespace RevitUtils.Maintenance;

public static class TypePurgeUtility
{
    [Obsolete]
    public static IDictionary<int, ElementId> PurgeAndGetValidConstructionTypeIds(Document doc)
    {
        List<BuiltInCategory> purgeBuiltInCategories =
        [
            BuiltInCategory.OST_Roofs,
            BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors,
        ];

        HashSet<ElementId> validTypeIds = new(100);
        HashSet<ElementId> invalidTypeIds = new(100);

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
                    failureOptions = failureOptions.SetFailuresPreprocessor(new global::RevitUtils.WarningSwallower());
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
