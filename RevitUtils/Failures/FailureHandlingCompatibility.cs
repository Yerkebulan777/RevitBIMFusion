using Autodesk.Revit.DB;

namespace RevitUtils.Failures;

internal sealed class FailuresPreprocessor : IFailuresPreprocessor
{
    private readonly FailurePreprocessor _inner = new();

    public string Output => _inner.Output;

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor) => _inner.PreprocessFailures(failuresAccessor);
}
