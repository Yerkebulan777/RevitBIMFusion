using CommonUtils.FileSystem;
using System.IO;
using System.Xml.Linq;

namespace ClashWorksModule.Core;

/// <summary>Where the ClashWorks settings files live and how they are read and written.</summary>
internal static class ClashSettingsFile
{
    public static string PathOf(string fileName) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "Settings",
        fileName);

    /// <summary>The root element, or null when there is no readable file with that root: the caller falls back to its defaults.</summary>
    public static XElement? Load(string path, string rootName)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            XElement? root = XDocument.Load(path).Root;
            return root?.Name == rootName ? root : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }

    public static void Save(XElement root, string targetPath)
    {
        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        var document = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        // Write a temp file and swap it in: a crash mid-save must not leave a cut-off settings file.
        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            document.Save(tempPath);
            FileCleaner.MoveOver(tempPath, targetPath);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tempPath);
        }
    }
}
