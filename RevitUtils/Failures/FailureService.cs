using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using System.Text;

namespace RevitUtils.Failures;

public sealed class FailurePreprocessor : IFailuresPreprocessor
{
    public string Output { get; private set; } = string.Empty;

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        FailureProcessingResult result = FailureService.ProcessFailures(failuresAccessor, out string output);
        Output = output;
        return result;
    }
}

public static class FailureService
{
    public static string ElementIdsToSemicolonDelimitedText(IEnumerable<ElementId> elementIds) => string.Join("; ", elementIds.Select(elementId => elementId.ToString()));

    public static string ReportFailureWarning(FailureMessageAccessor failure, FailureDefinitionRegistry failureRegistry)
    {
        StringBuilder builder = new();
        FailureSeverity failureSeverity = failure.GetSeverity();
        _ = builder.AppendLine(failure.GetDescriptionText());

        FailureDefinitionAccessor failureDefinition = failureRegistry.FindFailureDefinition(failure.GetFailureDefinitionId());

        if (failureSeverity is FailureSeverity.Error or FailureSeverity.Warning)
        {
            ICollection<ElementId> failingElementIds = failure.GetFailingElementIds();
            if (failingElementIds.Count > 0)
            {
                _ = builder.AppendLine("Failing element ids: " + ElementIdsToSemicolonDelimitedText(failingElementIds));
            }

            ICollection<ElementId> additionalElementIds = failure.GetAdditionalElementIds();
            if (additionalElementIds.Count > 0)
            {
                _ = builder.AppendLine("Additional element ids: " + ElementIdsToSemicolonDelimitedText(additionalElementIds));
            }
        }

        if (failureSeverity == FailureSeverity.Error)
        {
            if (failure.HasResolutions())
            {
                _ = builder.AppendLine("Applicable resolution types:\t");
                FailureResolutionType defaultResolutionType = failureDefinition.GetDefaultResolutionType();
                foreach (FailureResolutionType resolutionType in failureDefinition.GetApplicableResolutionTypes())
                {
                    if (defaultResolutionType.Equals(resolutionType))
                    {
                        string caption = failureDefinition.GetResolutionCaption(resolutionType);
                        _ = builder.AppendLine($"{resolutionType} {caption}");
                    }
                }
            }
            else
            {
                _ = builder.AppendLine("WARNING: no resolutions available");
            }
        }

        return builder.ToString();
    }

    public static FailureProcessingResult ProcessFailures(FailuresAccessor failuresAccessor, out string output)
    {
        FailureProcessingResult result = FailureProcessingResult.Continue;
        FailureDefinitionRegistry failureRegistry = Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
        IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
        output = string.Empty;

        if (failures.Any())
        {
            StringBuilder outputBuilder = new();
            try
            {
                foreach (FailureMessageAccessor failure in failures)
                {
                    _ = outputBuilder.AppendLine(ReportFailureWarning(failure, failureRegistry));
                    FailureSeverity failureSeverity = failure.GetSeverity();

                    if (failureSeverity == FailureSeverity.Warning)
                    {
                        failuresAccessor.DeleteWarning(failure);
                    }
                    else if (failureSeverity == FailureSeverity.Error && failure.HasResolutions())
                    {
                        if (failure.HasResolutionOfType(FailureResolutionType.UnlockConstraints))
                        {
                            failure.SetCurrentResolutionType(FailureResolutionType.UnlockConstraints);
                        }
                        else if (failure.HasResolutionOfType(FailureResolutionType.DetachElements))
                        {
                            failure.SetCurrentResolutionType(FailureResolutionType.DetachElements);
                        }
                        else if (failure.HasResolutionOfType(FailureResolutionType.SkipElements))
                        {
                            failure.SetCurrentResolutionType(FailureResolutionType.SkipElements);
                        }

                        failuresAccessor.ResolveFailure(failure);
                        result = FailureProcessingResult.ProceedWithCommit;
                    }
                    else
                    {
                        result = FailureProcessingResult.ProceedWithRollBack;
                    }
                }

                output = outputBuilder.ToString();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // WHY: обработчик сам сломался — модель могла быть частично изменена;
                // Continue отдал бы решение Revit, rollback безопаснее.
                CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(FailureService))
                    .LogError(ex, "Failure preprocessor aborted; rolling back transaction");
                output = outputBuilder.ToString();
                result = FailureProcessingResult.ProceedWithRollBack;
            }
        }

        return result;
    }

    /// <summary>Подключает failures-preprocessor к транзакции и возвращает контейнер,
    /// из которого после Commit/RollBack можно прочитать описания failures.</summary>
    public static FailurePreprocessor SetTransactionFailureOptions(Transaction transaction)
    {
        FailurePreprocessor preprocessor = new();
        FailureHandlingOptions failureOptions = transaction.GetFailureHandlingOptions();
        failureOptions = failureOptions.SetFailuresPreprocessor(preprocessor);
        failureOptions = failureOptions.SetForcedModalHandling(true);
        failureOptions = failureOptions.SetClearAfterRollback(true);
        transaction.SetFailureHandlingOptions(failureOptions);
        return preprocessor;
    }
}