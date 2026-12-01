using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using System.Text;

namespace RevitUtils.Failures;

public sealed class FailurePreprocessor : IFailuresPreprocessor
{
    private readonly bool _resolveFailures;
    private readonly bool _rollbackOnError;

    public FailurePreprocessor(bool resolveFailures = true, bool rollbackOnError = false)
    {
        _resolveFailures = resolveFailures;
        _rollbackOnError = rollbackOnError;
    }

    public string Output { get; private set; } = string.Empty;

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        FailureProcessingResult result = FailureService.ProcessFailures(
            failuresAccessor,
            out string output,
            _resolveFailures,
            _rollbackOnError);
        Output = output;
        return result;
    }
}

public static class FailureService
{
    public static string ReportFailureWarning(
        FailureMessageAccessor failure,
        FailureDefinitionRegistry failureRegistry,
        Document? document = null)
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
                _ = builder.AppendLine("Failing: " + DescribeElements(document, failingElementIds));
            }

            ICollection<ElementId> additionalElementIds = failure.GetAdditionalElementIds();
            if (additionalElementIds.Count > 0)
            {
                _ = builder.AppendLine("Additional: " + DescribeElements(document, additionalElementIds));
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

    public static FailureProcessingResult ProcessFailures(
        FailuresAccessor failuresAccessor,
        out string output,
        bool resolveFailures = true,
        bool rollbackOnError = false)
    {
        FailureProcessingResult result = FailureProcessingResult.Continue;
        FailureDefinitionRegistry failureRegistry = Autodesk.Revit.ApplicationServices.Application.GetFailureDefinitionRegistry();
        IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
        output = string.Empty;
        Document document = failuresAccessor.GetDocument();

        if (failures.Count > 0)
        {
            StringBuilder outputBuilder = new();
            try
            {
                foreach (FailureMessageAccessor failure in failures)
                {
                    _ = outputBuilder.AppendLine(ReportFailureWarning(failure, failureRegistry, document));
                    if (!resolveFailures)
                    {
                        // An unresolved error would open a dialog, and the worker's auto-click could pick a destructive button.
                        if (rollbackOnError && failure.GetSeverity() is FailureSeverity.Error or FailureSeverity.DocumentCorruption)
                        {
                            result = FailureProcessingResult.ProceedWithRollBack;
                        }

                        continue;
                    }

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
                CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(FailureService))
                    .LogError(ex, "Failure preprocessor aborted; rolling back transaction");
                output = outputBuilder.ToString();
                result = FailureProcessingResult.ProceedWithRollBack;
            }
        }

        return result;
    }

    public static FailurePreprocessor SetTransactionFailureOptions(
        Transaction transaction,
        bool resolveFailures = true,
        bool forcedModalHandling = true,
        bool rollbackOnError = false)
    {
        FailurePreprocessor preprocessor = new(resolveFailures, rollbackOnError);
        FailureHandlingOptions failureOptions = transaction.GetFailureHandlingOptions();
        failureOptions = failureOptions.SetFailuresPreprocessor(preprocessor);
        failureOptions = failureOptions.SetForcedModalHandling(forcedModalHandling);
        failureOptions = failureOptions.SetClearAfterRollback(true);
        transaction.SetFailureHandlingOptions(failureOptions);
        return preprocessor;
    }

    public static string DescribeElements(Document? document, IEnumerable<ElementId> elementIds) =>
        string.Join("; ", elementIds.Select(id => DescribeElement(document, id)));

    public static string DescribeReferences(Document document, IEnumerable<Reference> references) =>
        DescribeElements(document, references.Where(reference => reference is not null).Select(reference => reference.ElementId));

    public static string DescribeDimensionHosts(Dimension dimension)
    {
        try
        {
            return DescribeElements(dimension.Document, HostIds(dimension));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static string DescribeElement(Document? document, ElementId id)
    {
        if (document is null)
        {
            return id.ToString();
        }

        Element? element = document.GetElement(id);
        string category = element?.Category?.Name ?? "—";
        string text = id + " " + category;
        if (element is not Dimension dimension)
        {
            return text;
        }

        string hosts = DescribeDimensionHosts(dimension);
        return hosts.Length == 0 ? text : text + " ← " + hosts;
    }

    private static List<ElementId> HostIds(Dimension dimension)
    {
        var ids = new List<ElementId>();
        foreach (Reference reference in dimension.References)
        {
            if (reference is not null)
            {
                ids.Add(reference.ElementId);
            }
        }

        return ids;
    }
}