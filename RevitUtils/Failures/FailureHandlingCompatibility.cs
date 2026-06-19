using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Failures;

[Obsolete("Use FailureService instead.", false)]
public static class FailuresHanding
{
    public static string ElementIdsToSemicolonDelimitedText(IEnumerable<ElementId> elementIds) => FailureService.ElementIdsToSemicolonDelimitedText(elementIds);

    public static string ReportFailureWarning(FailureMessageAccessor failure, FailureDefinitionRegistry failureRegistry) => FailureService.ReportFailureWarning(failure, failureRegistry);

    public static FailureProcessingResult ProcessFailures(FailuresAccessor failuresAccessor, out string output) => FailureService.ProcessFailures(failuresAccessor, out output);

    public static void SetTransactionFailureOptions(Transaction transaction) => FailureService.SetTransactionFailureOptions(transaction);

    public static void SetFailuresAccessorFailureOptions(FailuresAccessor failuresAccessor) => FailureService.SetFailuresAccessorFailureOptions(failuresAccessor);

    public static string WithFailuresProcessingHandler(Autodesk.Revit.ApplicationServices.Application app, Func<string> action) => FailureService.WithFailuresProcessingHandler(app, action);

    public static string WithFailuresProcessingHandler(Autodesk.Revit.ApplicationServices.Application app, Func<string> action, ILogger? logger) => FailureService.WithFailuresProcessingHandler(app, action, logger);
}

internal sealed class FailuresPreprocessor : IFailuresPreprocessor
{
    private readonly FailurePreprocessor _inner = new();

    public string Output => _inner.Output;

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor) => _inner.PreprocessFailures(failuresAccessor);
}
