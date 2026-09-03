using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class FilePathHelper
{
    /// <summary>Путь центральной модели; иначе null.</summary>
    public static string TryGetWorksharingCentralPath(Document document)
    {
        if (document.IsWorkshared)
        {
            try
            {
                ModelPath modelPath = document.GetWorksharingCentralModelPath();
                return ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
            }
            catch (Exception)
            {
                throw new Exception($"Не удалось получить центральный путь модели для документа: {document.PathName}");
            }
        }

        return document.PathName;
    }
}
