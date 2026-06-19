using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System.Diagnostics;

namespace RevitUtils.Helpers;

public static class RevitFileHelper
{

    public static int GetRevitVersion()
    {
        int revitVersion = 0;
#if REVIT2019
        revitVersion = 2019;
#elif REVIT2023
        revitVersion = 2023;
#elif REVIT2024
        revitVersion = 2024;
#elif REVIT2025
        revitVersion = 2025;
#elif REVIT2026
        revitVersion = 2026;
#endif
        return revitVersion;
    }


    /// <summary>Проверяет, истёк ли таймаут (в минутах) от startTime.</summary>
    public static bool IsTimeOut(ref DateTime startTime, int timer = 100)
    {
        var duration = TimeSpan.FromMinutes(timer);

        TimeSpan elapsedTime = DateTime.Now - startTime;

        return elapsedTime > duration;
    }


    public static void SaveAs(Document doc, string filePath, WorksharingSaveAsOptions? options = null, int maxBackups = 25)
    {
        ModelPath modelPathObj = ModelPathUtils.ConvertUserVisiblePathToModelPath(filePath);

        SaveAsOptions saveAsOptions = new()
        {
            Compact = true,
            OverwriteExistingFile = true
        };

        if (options != null)
        {
            options.SaveAsCentral = true;
            saveAsOptions.SetWorksharingOptions(options);
            saveAsOptions.MaximumBackups = maxBackups;
        }

        doc.SaveAs(modelPathObj, saveAsOptions);
    }


    public static void CloseRevitApplication(UIApplication uiapp, Document document)
    {
        var currentProcess = Process.GetCurrentProcess();

        try
        {
            TerminateActiveDocument(uiapp, document);
        }
        finally
        {
            currentProcess?.Kill();
            currentProcess?.Dispose();
        }

    }


    private static void TerminateActiveDocument(UIApplication uiapp, Document document)
    {
        try
        {
            if (document != null && document.IsValidObject && document.Close(false))
            {
                uiapp.Application.PurgeReleasedAPIObjects();
                Thread.Sleep(100);
            }
        }
        finally
        {
            _ = uiapp.ActiveUIDocument.Document;
        }
    }





}
