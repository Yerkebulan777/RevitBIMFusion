using Autodesk.Revit.DB;
using CommonUtils.FileSystem;

namespace RevitUtils.RevitHelpers
{
    internal static class RevitFilePathHelper
    {
        public static string GetProjectDirectory(Document doc, out string revitFilePath)
        {
            revitFilePath = GetRevitFilePath(doc);
            return PathHelper.LocateDirectory(revitFilePath, "*PROJECT*");
        }

        public static string GetExportDirectory(Document doc, out string revitFilePath, string folderName)
        {
            revitFilePath = GetRevitFilePath(doc);
            return PathHelper.DetermineDirectory(revitFilePath, folderName);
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
}
