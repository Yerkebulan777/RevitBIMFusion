using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace RevitUtils.Helpers;

public static class RevitFileHelper
{
    /// <summary>Открытие модели в headless-режиме: аудит и отсоединение от центральной со всеми рабочими наборами.</summary>
    public static OpenOptions CreateAuditDetachOptions()
    {
        var options = new OpenOptions
        {
            Audit = true,
            DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets,
        };

        options.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));

        return options;
    }


    /// <summary>Сохраняет документ со сжатием и создаёт центральную модель при совместной работе.</summary>
    public static void SaveAs(Document document, ModelPath modelPath)
    {
        bool isWorkshared = document.IsWorkshared;

        try
        {
            using var options = new SaveAsOptions
            {
                OverwriteExistingFile = true,
                Compact = true,
                MaximumBackups = 25,
            };
            using WorksharingSaveAsOptions? worksharingOptions = isWorkshared
                ? new WorksharingSaveAsOptions { SaveAsCentral = true }
                : null;

            if (worksharingOptions is not null)
            {
                options.SetWorksharingOptions(worksharingOptions);
            }

            document.SaveAs(modelPath, options);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            throw new IOException($"Не удалось сохранить модель (workshared={isWorkshared})", ex);
        }
    }


    public static void CloseRevitApplication(UIApplication? uiapp, Process? proc = null)
    {
        Process process = proc ?? Process.GetCurrentProcess();

        try
        {
            if (uiapp is not null)
            {
                uiapp.Application.PurgeReleasedAPIObjects();

                UIDocument? activeUiDoc = uiapp.ActiveUIDocument;
                Document? activeDocument = activeUiDoc?.Document;

                if (activeDocument != null && activeDocument.Close(false))
                {
                    Thread.Sleep(100);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Активный документ нельзя закрыть из Revit API — ниже всё равно Kill.
            CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(RevitFileHelper))
                .LogWarning(ex, "Close before Kill failed; proceeding with process kill");
        }
        finally
        {
            process.Kill();
        }
    }


}
