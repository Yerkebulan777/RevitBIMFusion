using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using ClashWorksModule.Ui;
using CommonUtils.Logging;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure;
using RevitBIMFusion.Infrastructure.Ui;
using RevitUtils.Helpers;
using RevitUtils.Hosting;
using System.IO;
using WorkerBridge.Commands;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion;

public sealed class Application : ExternalApplication
{
#if REVIT2023
    private const string WebView2BrowserFolderEnvVar = "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER";
    private static readonly string DisabledWebView2Folder = Path.Combine(Path.GetTempPath(), "RevitBIMFusion-NoWebView2");

    private bool _blockedStartupWebView2;
    private DateTime? _restoreWebView2AtUtc;
#endif
    private Autodesk.Revit.UI.ExternalEvent? _workerEvent;
    private DateTime? _workerRaiseDeadline;

    public override void OnStartup()
    {
        AssemblyResolver.Install();
        AbortOnIncompleteDeploy();

        try
        {
            AppServices.Initialize();
            bool isHeadless = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TaskFilePathResolver.TaskFileEnvVar));
#if REVIT2023
            BlockStartupWebView2(isHeadless);
#endif
            RibbonPanelBuilder.Create(Application, interactive: !isHeadless);
            TaskScheduler.UnobservedTaskException += LogUnobservedTaskException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            if (TaskFilePathResolver.TryResolveEnvTaskFile(out _))
            {
                _workerEvent = Autodesk.Revit.UI.ExternalEvent.Create(new WorkerEventHandler());
                Application.Idling += RaiseWorkerEvent;
            }
            else if (isHeadless)
            {
                ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();
                logger.LogCritical("REVITBIMFUSION_TASK_FILE is set but cannot be read; closing Revit");
                ShutdownLoggingAndKillInHeadless();
                return;
            }

            if (!isHeadless)
            {
                NwcSourceDocuments.Subscribe(Application.ControlledApplication);
            }

            LogManager.DiscardCleanStartupLog();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TaskFilePathResolver.TaskFileEnvVar)))
            {
#if REVIT2023
                RestoreStartupWebView2Core();
#endif
                throw new InvalidOperationException("Failed to initialize RevitBIMFusion application.", ex);
            }

            // Nobody is there to close an error dialog: report the failure and close Revit.
            ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();
            logger.LogCritical(ex, "Startup failed; closing headless Revit");
            if (TaskFilePathResolver.TryResolveEnvTaskFile(out string? taskFilePath))
            {
                WriteHeadlessFailure(taskFilePath!, $"RevitBIMFusion: ошибка запуска add-in: {ex.Message}", logger);
            }

            ShutdownLoggingAndKillInHeadless();
        }
    }


    private static void AbortOnIncompleteDeploy()
    {
        ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();
        string addinDir = Path.GetDirectoryName(typeof(Application).Assembly.Location) ?? string.Empty;

        IReadOnlyList<string> missing;
        try
        {
            missing = AssemblyResolver.FindMissingDependencies(PdfFilesMerger.AssemblyNames, PdfFilesMerger.AssemblyNames);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Deploy check skipped: {Dir}", addinDir);
            return;
        }

        if (missing.Count == 0)
        {
            logger.LogInformation("Deploy OK: {Dir}", addinDir);
            return;
        }

        logger.LogCritical("Deploy incomplete in {Dir}, missing: {Missing}", addinDir, string.Join(", ", missing));

        string message = $"RevitBIMFusion: неполная установка add-in.\n\n"
            + $"Не найдены сборки: {string.Join(", ", missing)}\n\n"
            + "Пересоберите и переустановите add-in (при закрытом Revit).";

        bool headless = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TaskFilePathResolver.TaskFileEnvVar));
        if (!headless)
        {
            _ = TaskDialog.Show("RevitBIMFusion", message);
            return;
        }

        if (TaskFilePathResolver.TryResolveEnvTaskFile(out string? taskFilePath))
        {
            WriteHeadlessFailure(taskFilePath!, message, logger);
        }

        ShutdownLoggingAndKillInHeadless();
    }


    private static void WriteHeadlessFailure(string taskFilePath, string message, ILogger logger)
    {
        try
        {
            TaskFile task = TaskFileParser.Parse(taskFilePath);
            _ = ResultFileWriter.WriteSafe(task.ResultFilePath, ResultFile.Failed(message), logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Cannot write result for {TaskPath}", taskFilePath);
        }
    }


    private void RaiseWorkerEvent(object? sender, IdlingEventArgs e)
    {
        if (_workerEvent is null)
        {
            Application.Idling -= RaiseWorkerEvent;
            return;
        }

        ExternalEventRequest request = _workerEvent.Raise();
        if (request is ExternalEventRequest.Accepted or ExternalEventRequest.Pending)
        {
            Application.Idling -= RaiseWorkerEvent;
            return;
        }

        _workerRaiseDeadline ??= DateTime.UtcNow.AddSeconds(30);
        if (DateTime.UtcNow < _workerRaiseDeadline)
        {
            return;
        }

        Application.Idling -= RaiseWorkerEvent;
        ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();
        logger.LogCritical("Worker external event was not accepted within 30 seconds; closing Revit");
        if (TaskFilePathResolver.TryResolveEnvTaskFile(out string? taskFilePath))
        {
            WriteHeadlessFailure(taskFilePath!, "RevitBIMFusion: не удалось запустить обработчик задания (Revit занят).", logger);
        }

        ShutdownLoggingAndKillInHeadless();
    }


    public override void OnShutdown()
    {
        // The clash window unsubscribes from UIApplication events when it closes; do that while the application is still valid.
        NwcSourceDocuments.Unsubscribe(Application.ControlledApplication);
        ClashReviewWindow.CloseOpenWindow();
#if REVIT2023
        RestoreStartupWebView2Core();
#endif
        Application.Idling -= RaiseWorkerEvent;
        TaskScheduler.UnobservedTaskException -= LogUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
    }

#if REVIT2023
    // WHY: Revit 2023's CefSharp (libcef.dll) crashes with FATAL:hwnd_util.cc(63) 1400 when
    // ADPSDK 7.x (AdpSDKUI.dll) loads Edge WebView2 in-process during "manage involvement".
    private void BlockStartupWebView2(bool isHeadless)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(WebView2BrowserFolderEnvVar)))
        {
            return;
        }

        Environment.SetEnvironmentVariable(WebView2BrowserFolderEnvVar, DisabledWebView2Folder);
        _blockedStartupWebView2 = true;

        if (!isHeadless)
        {
            Application.Idling += RestoreStartupWebView2;
        }
    }

    private void RestoreStartupWebView2(object? sender, IdlingEventArgs e)
    {
        _restoreWebView2AtUtc ??= DateTime.UtcNow.AddSeconds(5);
        if (DateTime.UtcNow < _restoreWebView2AtUtc)
        {
            return;
        }

        RestoreStartupWebView2Core();
    }

    private void RestoreStartupWebView2Core()
    {
        Application.Idling -= RestoreStartupWebView2;
        _restoreWebView2AtUtc = null;
        if (!_blockedStartupWebView2)
        {
            return;
        }

        _blockedStartupWebView2 = false;
        if (string.Equals(Environment.GetEnvironmentVariable(WebView2BrowserFolderEnvVar), DisabledWebView2Folder, StringComparison.Ordinal))
        {
            Environment.SetEnvironmentVariable(WebView2BrowserFolderEnvVar, null);
        }
    }
#endif


    private static void LogUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        // Handler is process-wide: other add-ins' faulted tasks land here too, so never kill Revit from it.
        try
        {
            ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();

            if (args.Exception is AggregateException aggregateEx)
            {
                foreach (Exception innerEx in aggregateEx.InnerExceptions)
                {
                    logger.LogError(innerEx, "Unobserved task exception");
                }
            }
            else
            {
                logger.LogError(args.Exception, "Unobserved task exception");
            }
        }
        finally
        {
            args.SetObserved();
        }
    }


    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();

            if (e.ExceptionObject is Exception ex)
            {
                logger.LogCritical(ex, "Unhandled AppDomain exception; terminating={IsTerminating}", e.IsTerminating);
            }
            else
            {
                logger.LogCritical("Unhandled AppDomain exception (non-Exception); terminating={IsTerminating}", e.IsTerminating);
            }
        }
        finally
        {
            if (TaskFilePathResolver.TryResolveEnvTaskFile(out _))
            {
                ShutdownLoggingAndKillInHeadless();
            }
            else
            {
                LogManager.Shutdown();
            }
        }
    }


    private static void ShutdownLoggingAndKillInHeadless()
    {
        LogManager.Shutdown();
        RevitFileHelper.CloseRevitApplication(null);
    }



}


file sealed class WorkerEventHandler : IExternalEventHandler
{
    public void Execute(UIApplication application)
    {
        ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();

        if (!TaskFilePathResolver.TryResolveEnvTaskFile(out string? taskFilePath))
        {
            logger.LogCritical("Headless worker started without a readable task file; closing Revit");
            RevitFileHelper.CloseRevitApplication(application);
            return;
        }

        WorkerCommandHandler handler = AppServices.CreateWorkerHandler();
        Result result = handler.Execute(application, taskFilePath!, out string message);
        logger.LogInformation("Headless worker command finished: result={Result}, message={Message}", result, message);
    }

    public string GetName() => "RevitBIMFusion.Worker";
}
