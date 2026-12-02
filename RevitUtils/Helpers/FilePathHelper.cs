using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class FilePathHelper
{
    public static string? TryGetCentralModelPath(Document document, ILogger? logger = null)
    {
        if (!document.IsWorkshared)
        {
            return null;
        }

        try
        {
            return GetCentralModelPath(document);
        }
        catch (InvalidOperationException ex)
        {
            logger?.LogDebug(ex, "Could not resolve central path for {Title}", document.Title);
            return null;
        }
    }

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
