using System.Diagnostics;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Logging;
using FamilyAutoValidator.Core;
using FamilyAutoValidator.Revit;
using FamilyAutoValidator.Ui;
using RevitUtils.Commands;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Commands;

public sealed class FamilyAutoValidateHandler : IApplicationCommandHandler
{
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

        // До первого запроса к API: ошибки входа и загрузки ПЧ тоже попадают в лог FAMVAL.
        LogManager.Initialize(doc.Title, "FAMVAL");
        if (!TryGetStartOptions(commandData.Application, out int packageNumber, out FamilyValidationService service))
        {
            message = string.Empty;
            return Result.Cancelled;
        }

        string reportPath = FmReportPaths.ModelReport(doc.PathName, doc.Title);
        FmValidationRun run = service.Validate(doc, packageNumber, reportPath);
        ShowResult(run);
        message = string.Empty;
        return Result.Succeeded;
    }

    /// <summary>Запрашивает настройки, если сохранённый ПЧ или учётные данные требуют обновления.</summary>
    private static bool TryGetStartOptions(UIApplication application, out int packageNumber, out FamilyValidationService service)
    {
        var logger = LoggerFactory.CreateLogger<FamilyValidationService>();
        service = new FamilyValidationService(logger);
        List<int>? availablePackageNumbers = null;
        if (FamilyValidationSettings.Load().PackageNumber is { } saved && CredentialStore.TryGet(out _, out _))
        {
            availablePackageNumbers = service.GetAvailablePackageNumbers();
            if (availablePackageNumbers.Contains(saved))
            {
                packageNumber = saved;
                return true;
            }
        }

        if (FamilyAutoValidateSettingsHandler.Show(application, availablePackageNumbers) != Result.Succeeded
            || FamilyValidationSettings.Load().PackageNumber is not { } reloaded)
        {
            packageNumber = 0;
            return false;
        }

        service = new FamilyValidationService(logger);
        packageNumber = reloaded;
        return true;
    }

    private static void ShowResult(FmValidationRun run)
    {
        var dialog = new TaskDialog("Проверка семейств")
        {
            MainInstruction = $"Проверка завершена: {run.Summary.PercentText}% валидации.",
            MainContent = (run.Project.ProjectName.Length == 0 ? "Проект: не найден в BI Design" : $"Проект: {run.Project.ProjectName} (шифр {run.Project.Code})") + $", ПЧ {run.PackageNumber}.\n"
                + $"Семейств: {run.Summary.FamilyCount}, с ошибками: {run.Summary.FamilyErrorCount}.\n"
                + $"Системных типов: {run.Summary.TypeSizeCount}, с ошибками: {run.Summary.TypeSizeErrorCount}.\n"
                + $"Отчёт: {run.ReportPath}",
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
