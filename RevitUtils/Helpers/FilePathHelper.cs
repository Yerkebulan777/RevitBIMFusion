using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class FilePathHelper
{
    /// <summary>Путь центральной модели; иначе null.</summary>
    public static string TryGetWorksharingCentralPath(Document document)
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
            catch (Exception)
            {
                throw new Exception($"Не удалось получить центральный путь модели для документа: {document.PathName}");
            }
        }

        return path;
    }
}
