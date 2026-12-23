using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

namespace ClashWorksModule.Revit;

/// <summary>Commits one task or cut. A native retry requires a confirmed rollback of the family attempt.</summary>
internal static class ClashOpeningTransaction
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningTransaction));

    // A null result requests a rollback. The caller may retry only after Revit confirms it.
    public static ElementId? RunTransaction(Document document, string transactionName, string defaultFailureReason,
        Func<ElementId?> body, bool retryFamilyCut = false, bool rollBackCutFailures = false)
    {
        using var transaction = new Transaction(document, transactionName);
        if (transaction.Start() != TransactionStatus.Started)
        {
            throw new ClashOpeningException("Revit не даёт изменить модель. Повторите попытку.");
        }

        var failures = new RollBackTaskFailures { AnyCutFailure = rollBackCutFailures };
        using FailureHandlingOptions handling = transaction.GetFailureHandlingOptions()
            .SetFailuresPreprocessor(failures)
            .SetClearAfterRollback(true)
            .SetForcedModalHandling(true);
        transaction.SetFailureHandlingOptions(handling);

        ElementId? id;
        try
        {
            id = body();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            RollBack(transaction);
            // The reason is kept for the log; the handler writes the single line for a rejection.
            throw new ClashOpeningException($"Ошибка Revit: {ex.Message}", ex)
            {
                Details = $"transaction \"{transactionName}\" rejected by Revit"
            };
        }
        catch
        {
            RollBack(transaction);
            throw;
        }

        if (id is null)
        {
            if (transaction.RollBack() != TransactionStatus.RolledBack)
            {
                throw new ClashOpeningException("Семейство не удалось убрать, отверстие не создано.");
            }
            return null;
        }
        if (retryFamilyCut)
        {
            failures.NewFamilyId = id;
        }
        TransactionStatus status = transaction.Commit();
        if (status != TransactionStatus.Committed)
        {
            if (status == TransactionStatus.RolledBack && failures.OnlyNewFamilyCutFailed)
            {
                _logger.LogWarning("Revit rejected the family cut: {Errors}", string.Join("; ", failures.Errors));
                return null;
            }
            string reason = failures.Reason is { } text ? text : defaultFailureReason;
            string errorDetails = failures.Errors.Count > 0 ? $"; errors=[{string.Join("; ", failures.Errors)}]" : "";
            string warningDetails = failures.Warnings.Count > 0 ? $"; warnings=[{string.Join("; ", failures.Warnings)}]" : "";
            throw new ClashOpeningException($"Операция отменена. {reason}")
            {
                Details = $"transaction \"{transactionName}\" rolled back{errorDetails}{warningDetails}"
            };
        }
        if (failures.Warnings.Count > 0)
        {
            _logger.LogWarning(
                "Transaction \"{Transaction}\" committed with {Count} Revit warning(s): {Warnings}",
                transactionName,
                failures.Warnings.Count,
                string.Join("; ", failures.Warnings));
        }
        return id;
    }

    private static void RollBack(Transaction transaction)
    {
        if (transaction.GetStatus() == TransactionStatus.Started)
        {
            _ = transaction.RollBack();
        }
    }

    internal sealed class RollBackTaskFailures : IFailuresPreprocessor
    {
        /// <summary>A sketch scope shows a kept warning in a dialog; deleting it lets a batch run go on.</summary>
        public bool DeleteWarnings { get; set; }

        public ElementId? NewFamilyId { get; set; }
        public bool AnyCutFailure { get; set; }
        private int _cutErrors;
        public bool OnlyNewFamilyCutFailed => NewFamilyId is not null && _cutErrors > 0 && _cutErrors == Errors.Count;
        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];
        public string? Reason => Errors.Count > 0 ? Errors[0] : null;

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failures)
        {
            foreach (FailureMessageAccessor message in failures.GetFailureMessages())
            {
                FailureDefinitionId id = message.GetFailureDefinitionId();
                FailureSeverity severity = message.GetSeverity();
                bool cutFailure = IsCutFailure(id)
                    && (AnyCutFailure || (NewFamilyId is not null && message.GetFailingElementIds().Contains(NewFamilyId)));
                if (severity >= FailureSeverity.Error
                    || cutFailure
                    || id == BuiltInFailures.OverlapFailures.DuplicateInstances
                    || id == BuiltInFailures.PerformanceFailures.DuplicateInstances)
                {
                    if (cutFailure)
                    {
                        _cutErrors++;
                    }
                    Errors.Add(message.GetDescriptionText());
                }
                else if (severity == FailureSeverity.Warning)
                {
                    Warnings.Add(message.GetDescriptionText());
                    if (DeleteWarnings)
                    {
                        failures.DeleteWarning(message);
                    }
                }
            }
            return Errors.Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }

        private static bool IsCutFailure(FailureDefinitionId id) =>
            id == BuiltInFailures.CutFailures.CannotCutInstanceOut
            || id == BuiltInFailures.CutFailures.CannotCutInstanceOutWarn
            || id == BuiltInFailures.CutFailures.CannotCutInstanceOutError
            || id == BuiltInFailures.CutFailures.CannotCutInstanceOutGen
            || id == BuiltInFailures.CutFailures.CannotCutInstanceOutGenWarn
            || id == BuiltInFailures.CutFailures.CannotCutInstanceOutGenError
            || id == BuiltInFailures.CutFailures.CantCutHostWithInstance;
    }
}
