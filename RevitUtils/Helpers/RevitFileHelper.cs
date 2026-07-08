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
