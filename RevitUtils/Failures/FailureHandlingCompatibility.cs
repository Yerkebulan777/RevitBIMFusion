using Autodesk.Revit.DB;

namespace RevitUtils.Failures;

[Obsolete("Use FailureHandlingService instead.", false)]
public static class FailuresHanding
{
    public static string ElementIdsToSemicolonDelimitedText(IEnumerable<ElementId> elementIds)
    {
        return FailureHandlingService.ElementIdsToSemicolonDelimitedText(elementIds);
    }

    public static string ReportFailureWarning(FailureMessageAccessor failure, FailureDefinitionRegistry failureRegistry)
    {
        return FailureHandlingService.ReportFailureWarning(failure, failureRegistry);
    }

    public static FailureProcessingResult ProcessFailures(FailuresAccessor failuresAccessor, out string output)
    {
        return FailureHandlingService.ProcessFailures(failuresAccessor, out output);
    }

    public static void SetTransactionFailureOptions(Transaction transaction)
    {
        FailureHandlingService.SetTransactionFailureOptions(transaction);
    }

    public static void SetFailuresAccessorFailureOptions(FailuresAccessor failuresAccessor)
    {
        FailureHandlingService.SetFailuresAccessorFailureOptions(failuresAccessor);
    }

    public static string WithFailuresProcessingHandler(Autodesk.Revit.ApplicationServices.Application app, Func<string> action)
    {
        return FailureHandlingService.WithFailuresProcessingHandler(app, action);
    }
}

internal sealed class FailuresPreprocessor : IFailuresPreprocessor
{
    private readonly FailurePreprocessor _inner = new();

    public string Output => _inner.Output;

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        return _inner.PreprocessFailures(failuresAccessor);
    }
}
