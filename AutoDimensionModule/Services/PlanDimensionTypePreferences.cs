using CommonUtils.FileSystem;
using System.IO;
using System.Xml.Linq;

namespace AutoDimensionModule.Services;

/// <summary>Имена выбранных линейных типов H/V в XML-файле настроек.</summary>
internal readonly record struct PlanDimensionTypeNames(string Horizontal, string Vertical);

/// <summary>
/// Последние выбранные типы размеров: Documents/RevitBIMFusion/AutoDimension.xml.
/// Ошибки IO/XML не пробрасываются.
/// </summary>
internal static class PlanDimensionTypePreferences
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "AutoDimension.xml");

    internal static PlanDimensionTypeNames? TryLoad(string path)
    {
        try
        {
            XElement? root = XDocument.Load(path, LoadOptions.None).Root;
            if (root is null || root.Name.LocalName != "AutoDimension")
            {
                return null;
            }

            return new PlanDimensionTypeNames(
                root.Element("HorizontalType")?.Value ?? string.Empty,
                root.Element("VerticalType")?.Value ?? string.Empty);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
    }

    internal static bool TrySave(string path, PlanDimensionTypeNames names)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = DirectoryLocator.EnsureCreated(directory);
            }

            new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement(
                    "AutoDimension",
                    new XElement("HorizontalType", names.Horizontal),
                    new XElement("VerticalType", names.Vertical))).Save(path);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return false;
        }
    }

    internal static int IndexOfName(IReadOnlyList<string> typeNames, string? savedName)
    {
        if (string.IsNullOrEmpty(savedName))
        {
            return 0;
        }

        for (int i = 0; i < typeNames.Count; i++)
        {
            if (string.Equals(typeNames[i], savedName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }
}
