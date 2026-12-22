using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Logging;
using FamilyAutoValidator.Core;
using FamilyAutoValidator.Revit;
using FamilyAutoValidator.Ui;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Commands;

public sealed class FamilyAutoValidateHandler : IApplicationCommandHandler
{
    private static int _running;

    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uidoc is null)
        {
            message = "Откройте проект Revit.";
            return Result.Failed;
        }

        Document doc = uidoc.Document;
        if (string.IsNullOrEmpty(doc.PathName))
        {
            message = "Сохраните модель перед проверкой — отчёт сохраняется рядом с файлом модели.";
            return Result.Failed;
        }

        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            message = string.Empty;
            return Result.Cancelled;
        }

        try
        {
            // До первого запроса к API: ошибки входа и загрузки ПЧ тоже попадают в лог FAMVAL.
            LogManager.Initialize(doc.Title, "FAMVAL");
            var logger = LoggerFactory.CreateLogger<FamilyValidationService>();
            string reportPath = FmReportPaths.ModelReport(doc.PathName, doc.Title);
            string title = doc.Title;
            string modelPath = doc.PathName;
            FmCollectedFamilies collected = FamilyValidationCollector.Collect(doc);
            UIApplication application = commandData.Application;
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;

            _ = Task.Run(() =>
            {
                try
                {
                    RunValidation(dispatcher, application, logger, collected, title, modelPath, reportPath);
                }
                finally
                {
                    _ = Interlocked.Exchange(ref _running, 0);
                }
            });
        }
        catch
        {
            _ = Interlocked.Exchange(ref _running, 0);
            throw;
        }

        message = string.Empty;
        return Result.Succeeded;
    }

    private static void RunValidation(Dispatcher dispatcher, UIApplication application, ILogger<FamilyValidationService> logger,
        FmCollectedFamilies collected, string title, string modelPath, string reportPath)
    {
        try
        {
            var service = new FamilyValidationService(logger);
            List<int>? availablePackageNumbers = null;
            if (FamilyValidationSettings.Load().PackageNumber is { } saved && CredentialStore.TryGet(out _, out _))
            {
                availablePackageNumbers = service.GetAvailablePackageNumbers();
                if (availablePackageNumbers.Contains(saved))
                {
                    FmValidationRun savedRun = service.Validate(collected, title, modelPath, saved, reportPath);
                    dispatcher.Invoke(() => ShowResult(savedRun));
                    return;
                }
            }

            int? packageNumber = dispatcher.Invoke(() =>
                FamilyAutoValidateSettingsHandler.Show(application, availablePackageNumbers) == Result.Succeeded
                    ? FamilyValidationSettings.Load().PackageNumber
                    : null);
            if (packageNumber is not { } selected)
            {
                return;
            }

            service = new FamilyValidationService(logger);
            FmValidationRun run = service.Validate(collected, title, modelPath, selected, reportPath);
            dispatcher.Invoke(() => ShowResult(run));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Family validation failed");
            if (!dispatcher.HasShutdownStarted)
            {
                _ = dispatcher.BeginInvoke(() => TaskDialog.Show("Проверка семейств", ex.Message));
            }
        }
    }

    private static void ShowResult(FmValidationRun run)
    {
        var dialog = new TaskDialog("Проверка семейств")
        {
            MainInstruction = $"Проверка завершена: {run.Summary.PercentText}% валидации.",
            MainContent = (run.Project.ProjectName.Length == 0 ? "Проект: не найден в BI Design" : $"Проект: {run.Project.ProjectName} (шифр {run.Project.Code})") + $", ПЧ {run.PackageNumber}.\n"
                + $"Семейств: {run.Summary.FamilyCount}, с ошибками: {run.Summary.FamilyErrorCount}.\n"
                + $"Системных типов: {run.Summary.TypeSizeCount}, с ошибками: {run.Summary.TypeSizeErrorCount}.\n"
                + $"Отчёт: {run.ReportPath}"
                + (run.ProjectWarning is { } warning ? $"\n\nВнимание. {warning}" : ""),
        };
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Открыть отчёт в Excel");
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Открыть папку с отчётом");
        switch (dialog.Show())
        {
            case TaskDialogResult.CommandLink1:
                Process.Start(new ProcessStartInfo(run.ReportPath) { UseShellExecute = true });
                break;
            case TaskDialogResult.CommandLink2:
                Process.Start(new ProcessStartInfo(Path.GetDirectoryName(run.ReportPath)!) { UseShellExecute = true });
                break;
        }
    }
}

public sealed class FamilyAutoValidateSettingsHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        message = string.Empty;
        return Show(commandData.Application);
    }

    internal static Result Show(UIApplication application, IReadOnlyList<int>? availablePackageNumbers = null)
    {
        var window = new ValidationSettingsWindow(availablePackageNumbers);
        _ = new System.Windows.Interop.WindowInteropHelper(window) { Owner = application.MainWindowHandle };
        return window.ShowDialog() == true ? Result.Succeeded : Result.Cancelled;
    }
}
