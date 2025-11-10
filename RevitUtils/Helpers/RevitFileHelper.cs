using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System.Diagnostics;

namespace RevitUtils.RevitHelpers
{
    public static class RevitFileHelper
    {

        public static int GetRevitVersion()
        {
            int revitVersion = 0;
#if REVIT2023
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


        public static bool IsTimeOut(ref DateTime startTime, int timer = 100)
        {
            TimeSpan duration = TimeSpan.FromMinutes(timer);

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


        public static void ClosePreviousDocument(UIApplication uiapp, ref Document document)
        {
            try
            {
                if (document != null && document.IsValidObject && document.Close(false))
                {
                    uiapp.Application.PurgeReleasedAPIObjects();
                    Thread.Sleep(1000);
                }
            }
            finally
            {
                document = uiapp.ActiveUIDocument.Document;
            }
        }


        public static void CloseRevitApplication()
        {
            Process currentProcess = Process.GetCurrentProcess();

            try
            {
                Thread.Sleep(1000);
            }
            finally
            {
                currentProcess?.Kill();
                currentProcess?.Dispose();
            }

        }


    }
}
