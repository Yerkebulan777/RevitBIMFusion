using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace AutoDimensionModule.Core;

public static class DimensionBatch
{
    private sealed record ViewRun(long Id, string Name, string Status, string Message, double Milliseconds = 0);

    public static string? GetViewValidationError(View view)
    {
        if (view.IsTemplate)
        {
            return "View template.";
        }
        if (view is not ViewPlan plan)
        {
            return $"ActiveView: {view.ViewType}";
        }
        if (plan.GenLevel is null)
        {
            return "Level: null.";
        }
        if (plan.ViewType != ViewType.FloorPlan)
        {
            return $"ActiveView: {plan.ViewType}.";
        }
        if (plan.Discipline != ViewDiscipline.Architectural)
        {
            return $"Discipline: {plan.Discipline}.";
        }
        Parameter orientation = plan.get_Parameter(BuiltInParameter.PLAN_VIEW_NORTH);
        return orientation is null || !orientation.HasValue || orientation.AsInteger() != 0
            ? "Orientation: Требуется Project North." : null;
    }

    public static DimensionResult Run(UIDocument uidoc, string outputDirectory, bool replaceForeignDimensions, bool largestViewOnly = false)
    {
        Document doc = uidoc.Document;
        string snapshotPath = Path.Combine(outputDirectory, "settings.xml");
        File.Copy(DimensionAlgorithmSettings.FilePath, snapshotPath);
        if (XDocument.Load(snapshotPath).Root?.Name != "AutoDimensionAlgorithm")
        {
            throw new InvalidDataException("Invalid AutoDimensionAlgorithm.xml root.");
        }
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(snapshotPath);
        using var sha = SHA256.Create();
        string settingsHash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(snapshotPath))).Replace("-", string.Empty);
        using var collector = new FilteredElementCollector(doc);
        List<ViewRun> views = [.. collector.OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
            .OrderBy(static view => ElementIdHelper.GetRaw(view.Id))
            .Select(view =>
            {
                string? error = GetViewValidationError(view);
                return new ViewRun(ElementIdHelper.GetRaw(view.Id), view.Name,
                    error is null ? "pending" : "skipped", error ?? string.Empty);
            })];
        if (largestViewOnly)
        {
            (int Index, ViewRun Row)[] pending = [.. views.Select((row, index) => (Index: index, Row: row))
                .Where(static item => item.Row.Status == "pending")];
            if (pending.Length > 1)
            {
                // Counts cover every visible element; ties keep the lowest view id.
                int[] counts = new int[pending.Length];
                string?[] countErrors = new string?[pending.Length];
                for (int i = 0; i < pending.Length; i++)
                {
                    try
                    {
                        counts[i] = new FilteredElementCollector(doc, ElementIdHelper.Create(pending[i].Row.Id)).GetElementCount();
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                    {
                        counts[i] = -1;
                        countErrors[i] = ex.Message;
                    }
                }

                int best = 0;
                for (int i = 1; i < counts.Length; i++)
                {
                    if (counts[i] > counts[best])
                    {
                        best = i;
                    }
                }

                for (int i = 0; i < pending.Length; i++)
                {
                    if (i != best)
                    {
                        string message = countErrors[i] is { } countError
                            ? $"Element count unavailable ({countError}); kept view {pending[best].Row.Id}."
                            : counts[i] != counts[best]
                                ? $"Not the largest view ({counts[i]} < {counts[best]} elements)."
                                : $"Tied at {counts[i]} elements; kept lower view id {pending[best].Row.Id}.";
                        views[pending[i].Index] = pending[i].Row with
                        {
                            Status = "skipped",
                            Message = message,
                        };
                    }
                }
            }
        }

        int attempted = 0, failed = 0;
        string? fatal = null;
        WriteReport();
        try
        {
            for (int i = 0; i < views.Count; i++)
            {
                ViewRun row = views[i];
                if (row.Status == "skipped")
                {
                    continue;
                }
                attempted++;
                views[i] = row with { Status = "running" };
                WriteReport();
                var watch = Stopwatch.StartNew();
                DimensionResult result = RunView(uidoc, ElementIdHelper.Create(row.Id), snapshotPath,
                    outputDirectory, replaceForeignDimensions);
                if (!result.IsComplete)
                {
                    failed++;
                }
                views[i] = row with
                {
                    Status = result.IsComplete ? "complete" : result.IsSuccess ? "partial" : "failed",
                    Message = !result.IsComplete && string.IsNullOrEmpty(result.Message)
                        ? "Dimensions were not fully created or references were rejected." : result.Message,
                    Milliseconds = watch.Elapsed.TotalMilliseconds,
                };
                WriteReport();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            fatal = ex.ToString();
            throw;
        }
        finally
        {
            WriteReport();
        }

        bool complete = attempted > 0 && failed == 0;
        string summary = attempted == 0 ? "No suitable floor plans."
            : $"Views attempted {attempted}, complete {attempted - failed}, failed/partial {failed}.";
        return new DimensionResult(complete, largestViewOnly ? summary + " Largest-view-only mode." : summary);

        void WriteReport()
        {
            var text = new StringBuilder("# AUTODIM batch\n\n");
            text.AppendLine($"Model: {doc.PathName}  ");
            text.AppendLine($"Revit: {doc.Application.VersionNumber}; AutoDimensionModule: {typeof(DimensionBatch).Assembly.GetName().Version}  ");
            text.AppendLine($"Settings: {DimensionAlgorithmSettings.FilePath}  ");
            text.AppendLine($"Settings SHA256: {settingsHash}  ");
            text.AppendLine($"Replace foreign dimensions: {replaceForeignDimensions}; Largest view only: {largestViewOnly}; Analysis: {settings.AnalysisEnabled}  ");
            text.AppendLine("Each attempted view is rolled back. No RVT is saved. Quality metrics are in view logs and optional analysis reports.\n");
            MarkdownTable.AppendHeader(text, "View ID", "View", "Status", "ms", "Message", "Log");
            foreach (ViewRun row in views)
            {
                MarkdownTable.AppendRow(text, row.Id, row.Name, row.Status,
                    row.Milliseconds.ToString("F1", CultureInfo.InvariantCulture), row.Message,
                    row.Status == "skipped" || row.Status == "pending" ? string.Empty : $"[log]({row.Id}.log)");
            }
            if (fatal is not null)
            {
                text.AppendLine("\nFatal error:\n\n```text\n" + fatal + "\n```");
            }
            string reportPath = Path.Combine(outputDirectory, "report.md");
            File.WriteAllText(reportPath + ".tmp", text.ToString());
            FileCleaner.MoveOver(reportPath + ".tmp", reportPath);
        }
    }

    private static DimensionResult RunView(UIDocument uidoc, ElementId viewId, string settingsSnapshotPath,
        string directory, bool replaceForeignDimensions)
    {
        var logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(DimensionBatch));
        string id = ElementIdHelper.GetRaw(viewId).ToString(CultureInfo.InvariantCulture);
        LogManager.Initialize(uidoc.Document.Title + " view " + id, "AUTODIM");
        string logPath = LogManager.ResolveLogger().FilePath;
        try
        {
            ViewPlan view = viewId.ToElement<ViewPlan>(uidoc.Document)
                ?? throw new InvalidOperationException("Plan view is no longer available.");
            if (!ViewHelper.ActivateAndRefresh(uidoc, view, logger))
            {
                return new DimensionResult(false, "Could not activate view.");
            }
            using var group = new TransactionGroup(uidoc.Document, "AUTODIM diagnostic view " + id);
            if (group.Start() != TransactionStatus.Started)
            {
                throw new InvalidOperationException("Could not start diagnostic transaction group.");
            }
            try
            {
                return PlanDimensionCoordinator.DimensionPlanView(view, replaceForeignDimensions,
                    Path.Combine(directory, id + ".analysis.md"), settingsSnapshotPath);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "View {Id} failed.", id);
                return new DimensionResult(false, ex.Message);
            }
            finally
            {
                if (group.RollBack() != TransactionStatus.RolledBack)
                {
                    throw new InvalidOperationException("Could not roll back view " + id + "; remaining views were not run.");
                }
                logger.LogInformation("View {Id}: diagnostic changes rolled back.", id);
            }
        }

        finally
        {
            LogManager.Shutdown();
            File.Copy(logPath, Path.Combine(directory, id + ".log"));
        }
    }
}
