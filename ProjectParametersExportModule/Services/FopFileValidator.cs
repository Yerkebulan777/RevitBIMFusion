using Autodesk.Revit.ApplicationServices;

namespace ProjectParametersExportModule.Services;

internal static class FopFileValidator
{
    public static void EnsureReadable(Application application, string filePath)
    {
        string originalPath = application.SharedParametersFilename;

        try
        {
            application.SharedParametersFilename = filePath;

            if (application.OpenSharedParameterFile() is null)
            {
                throw new InvalidOperationException("Revit не распознал сформированный ФОП.");
            }
        }
        finally
        {
            application.SharedParametersFilename = originalPath;
        }
    }
}
