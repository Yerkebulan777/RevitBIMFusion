using Autodesk.Revit.DB;

namespace RevitUtils.Failures;

[Obsolete("Use FailureService instead.", false)]
public static class FailuresHanding
{
    public static string ElementIdsToSemicolonDelimitedText(IEnumerable<ElementId> elementIds)
    {
        return FailureService.ElementIdsToSemicolonDelimitedText(elementIds);
    }

    public static string ReportFailureWarning(FailureMessageAccessor failure, FailureDefinitionRegistry failureRegistry)
    {
        return FailureService.ReportFailureWarning(failure, failureRegistry);
    }

    public static FailureProcessingResult ProcessFailures(FailuresAccessor failuresAccessor, out string output)
    {
        return FailureService.ProcessFailures(failuresAccessor, out output);
    }

    public static void SetTransactionFailureOptions(Transaction transaction)
    {
        FailureService.SetTransactionFailureOptions(transaction);
    }

    public static void SetFailuresAccessorFailureOptions(FailuresAccessor failuresAccessor)
    {
        FailureService.SetFailuresAccessorFailureOptions(failuresAccessor);
    }

    public static string WithFailuresProcessingHandler(Autodesk.Revit.ApplicationServices.Application app, Func<string> action)
    {
        return FailureService.WithFailuresProcessingHandler(app, action);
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
