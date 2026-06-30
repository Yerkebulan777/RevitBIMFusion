using Autodesk.Revit.DB;
using CommonUtils.FileSystem;

namespace RevitUtils.Helpers;

public static class FilePathHelper
{
    public static string GetProjectDirectory(Document doc, out string revitFilePath)
    {
        revitFilePath = GetRevitFilePath(doc);
        return DirectoryLocator.GetProjectDirectory(revitFilePath);
    }

    public static string GetRevitFilePath(Document document)
    {
        if (document.IsWorkshared && !document.IsDetached)
        {
            ModelPath modelPath = document.GetWorksharingCentralModelPath();
            return ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
        }
        return document.PathName;
    }

}
