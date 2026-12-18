using System.Diagnostics;
using Autodesk.Revit.DB;
using CommonUtils.Logging;
using FamilyAutoValidator.Core;
using FamilyAutoValidator.Web;
using Microsoft.Extensions.Logging;

namespace FamilyAutoValidator.Revit;

/// <summary>Полный цикл проверки одной модели: вход, проект и ПЧ, сбор данных, запрос, Excel-отчёт.</summary>
public sealed class FamilyValidationService(ILogger<FamilyValidationService> logger)
{
    private readonly FmTokenState _tokens = new();

    /// <param name="modelTitle">Имя модели для шифра и отчёта; по умолчанию — doc.Title (задаётся явно в headless-режиме).</param>
    public FmValidationRun Validate(Document doc, int packageNumber, string reportPath, string? modelTitle = null)
    {
        string title = modelTitle ?? doc.Title;
        FmCollectedFamilies collected = FamilyValidationCollector.Collect(doc);
        return Validate(collected, title, doc.PathName is { Length: > 0 } ? doc.PathName : title, packageNumber, reportPath);
    }

    /// <summary>Проверка уже собранных данных модели: сеть и запись отчёта не требуют Revit API и могут идти в фоне.</summary>
    public FmValidationRun Validate(FmCollectedFamilies collected, string title, string modelPath, int packageNumber, string reportPath)
    {
        var stopwatch = Stopwatch.StartNew();
        EnsureAuthenticated();
        FmProject project = ResolveProject(title);
        EnsurePackageNumber(packageNumber);
        logger.LogInformation("Validating {Model} against Family Manager", modelPath);
        logger.LogInformation("Collected {Families} families and system types for {Model}", collected.Entries.Count, title);

        FmValidationRequest request = FmValidationRequestBuilder.Build(title, project, packageNumber, collected.Entries, collected.AllFamilies);
        FmValidationRequest response = FmApiClient.Validate(_tokens, request);
        FmResponseApplier.Apply(collected.Entries, response);

        FmValidationSummary summary = FmSummaryCalculator.Compute(collected.Entries);
        var report = new FmModelReport(title, project, packageNumber, DateTime.Now, collected.Entries, summary);
        XlsxWriter.Write(reportPath, FmReportSheetsBuilder.BuildModelReport(report));

        stopwatch.Stop();
        logger.LogInformation(
            "Validation done for {Model}: {Percent}% in {ElapsedMs} ms, report {Report}",
            title,
            summary.Percent,
            stopwatch.ElapsedMilliseconds,
            reportPath);
        return new FmValidationRun(summary, project, packageNumber, title, reportPath);
    }

    /// <summary>Токен действителен — используем; иначе вход по сохранённым учётным данным.</summary>
    public void EnsureAuthenticated()
    {
        if (_tokens.IsValid)
        {
            return;
        }

        if (!CredentialStore.TryGet(out string login, out string password))
        {
            throw new FamilyValidationException("Логин и пароль Family Manager не сохранены. Нажмите «Настройки» и выполните вход.");
        }

        FmAuthClient.Login(login, password, _tokens);
    }

    internal List<int> GetAvailablePackageNumbers()
    {
        EnsureAuthenticated();
        return FmApiClient.GetPackageNumbers(_tokens);
    }

    private FmProject ResolveProject(string title)
    {
        if (!ProjectCodeResolver.TryParseCode(title, out int code))
        {
            throw new FamilyValidationException($"Не удалось определить шифр проекта из имени модели «{title}». Сохраните файл с именем по ИТЗ.");
        }

        List<FmProject> matches = FmApiClient.GetProjects(_tokens).FindAll(project => ProjectCodeResolver.NameStartsWithCode(project.ProjectName, code));
        if (matches.Count == 0)
        {
            // Как пользователь без выбранного проекта: через 1 с проверка с пустым проектом.
            logger.LogWarning("No BI Design project name starts with {Code}; validating without project in 1 s", code);
            Thread.Sleep(1000);
            return new FmProject();
        }

        if (matches.Count > 1)
        {
            string names = string.Join(", ", matches.Select(match => match.ProjectName));
            logger.LogWarning("Project code {Code} matches {Count} BI Design projects: {Names}. Using the first one.", code, matches.Count, names);
        }

        return matches[0];
    }

    private void EnsurePackageNumber(int packageNumber)
    {
        if (!FmApiClient.GetPackageNumbers(_tokens).Contains(packageNumber))
        {
            throw new FamilyValidationException($"ПЧ {packageNumber} недоступен. Проверьте значение в настройках.");
        }
    }
}
