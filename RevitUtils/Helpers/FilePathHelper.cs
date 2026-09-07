using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class FilePathHelper
{
    /// <summary>Путь центральной модели; иначе null.</summary>
    public static string GetCentralModelPath(Document document)
    {
        string path = document.PathName;
        if (document.IsWorkshared)
        {
            try
            {
                if (document.IsDetached)
                {
                    const string suffix = "_отсоединено";
                    return path.EndsWith(suffix, StringComparison.Ordinal) ? path[..^suffix.Length] : path;
                }

                ModelPath modelPath = document.GetWorksharingCentralModelPath();
                path = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                throw new InvalidOperationException(
                    $"Не удалось получить центральный путь модели для документа: {document.PathName}", ex);
            }
        }

        return path;
    }
}
