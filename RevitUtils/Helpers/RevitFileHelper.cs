using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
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
        catch (Exception)
        {
            // Активный документ нельзя закрыть из Revit API.
            // ниже все равно завершаем процесс Revit.
        }
        finally
        {
            process.Kill();
        }
    }


}
