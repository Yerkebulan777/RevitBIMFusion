using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using System.Text;


namespace RevitUtils.Failures;

public sealed class WarningSwallower : IFailuresPreprocessor
{
    private readonly StringBuilder _warningText = new();
    private readonly ILogger? _logger;

    public WarningSwallower()
        : this(logger: null)
    {
    }

    /// <summary>Создаёт подавитель предупреждений. При заданном логгере — пишет подавленные предупреждения в лог.</summary>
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
                _ = _warningText.AppendLine("Cannot resolve failures");
                EmitLog();
                return FailureProcessingResult.ProceedWithRollBack;
            }
            else
            {
                FailureResolutionType resolution = resolutionList.FirstOrDefault();
                _ = _warningText.AppendLine($"Fail: {failure.GetDescriptionText()} {resolution}");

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


    public string GetWarningMessage() => "Post Processing Failures: " + _warningText.ToString();

    private void EmitLog()
    {
        if (_logger is null || _warningText.Length == 0)
        {
            return;
        }

        // Очистка исключает повторный вывод предупреждений.
        string snapshot = _warningText.ToString();
        _ = _warningText.Clear();

        try
        {
            _logger.LogWarning("Revit warning swallowed: {WarningText}", snapshot);
        }
        catch
        {
            // Ошибка журнала не должна покидать IFailuresPreprocessor.
        }
    }
}
