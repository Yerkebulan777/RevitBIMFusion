using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class FilePathHelper
{
    /// <summary>Путь центральной модели; иначе null.</summary>
    public static string? TryGetWorksharingCentralPath(Document document)
    {
        if (!document.IsWorkshared)
        {
            return null;
        }

        try
        {
            ModelPath modelPath = document.GetWorksharingCentralModelPath();
            string path = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }
}
