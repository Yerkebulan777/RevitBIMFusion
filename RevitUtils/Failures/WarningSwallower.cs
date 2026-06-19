using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using System.Text;


namespace RevitUtils.Failures;

public sealed class WarningSwallower : IFailuresPreprocessor
{
    private readonly StringBuilder warningText = new();
    private readonly ILogger? _logger;

    public WarningSwallower()
        : this(logger: null)
    {
    }

    /// <summary>
    /// Creates a preprocessor that suppresses transaction warnings. When
    /// <paramref name="logger"/> is non-null, every failure processed
    /// during <see cref="PreprocessFailures"/> is also emitted through it
    /// so the swallowed warnings are persisted to the file log instead of
    /// vanishing silently.
    /// </summary>
    public WarningSwallower(ILogger? logger)
    {
        _logger = logger;
    }

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        foreach (FailureMessageAccessor failure in failuresAccessor.GetFailureMessages())
        {
            if (failure.GetSeverity() == FailureSeverity.None)
            {
                continue;
            }

            IList<FailureResolutionType> resolutionList = failuresAccessor.GetAttemptedResolutionTypes(failure);

            if (resolutionList.Count > 1)
            {
                _ = warningText.AppendLine("Cannot resolve failures");
                EmitLog();
                return FailureProcessingResult.ProceedWithRollBack;
            }
            else
            {
                FailureResolutionType resolution = resolutionList.FirstOrDefault();
                _ = warningText.AppendLine($"Fail: {failure.GetDescriptionText()} {resolution}");

                if (resolution == FailureResolutionType.Invalid)
                {
                    EmitLog();
                    return FailureProcessingResult.ProceedWithRollBack;
                }
                else if (resolution == FailureResolutionType.DeleteElements)
                {
                    ICollection<ElementId> ids = failure.GetFailingElementIds();
                    failuresAccessor.DeleteElements(ids.ToList());
                }
                else if (resolution == FailureResolutionType.Others)
                {
                    failuresAccessor.DeleteWarning(failure);
                }
                else
                {
                    failuresAccessor.ResolveFailure(failure);
                }

                EmitLog();
                return FailureProcessingResult.ProceedWithCommit;
            }
        }
        return FailureProcessingResult.Continue;
    }


    public string GetWarningMessage() => "Post Processing Failures: " + warningText.ToString();

    private void EmitLog()
    {
        if (_logger is null || warningText.Length == 0)
        {
            return;
        }

        // Snapshot then clear so the next batch does not re-emit the same text.
        string snapshot = warningText.ToString();
        _ = warningText.Clear();

        try
        {
            _logger.LogWarning("Revit warning swallowed: {WarningText}", snapshot);
        }
        catch
        {
            // Logging must never throw out of an IFailuresPreprocessor.
        }
    }
}
