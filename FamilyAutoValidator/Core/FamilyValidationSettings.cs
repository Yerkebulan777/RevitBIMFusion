using System.Globalization;
using System.IO;
using System.Xml.Linq;
using CommonUtils.FileSystem;

namespace FamilyAutoValidator.Core;

/// <summary>Настройки валидации: ПЧ и логин (пароль хранится только в Диспетчере учётных данных Windows).</summary>
public sealed class FamilyValidationSettings
{
    private const string RootName = "FamilyValidation";
    private const string PackageNumberName = "PackageNumber";
    private const string LoginName = "Login";

    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "RevitBIMFusion",
        "Settings",
        "FamilyValidation.xml");

    public int? PackageNumber { get; set; }

    public string Login { get; set; } = string.Empty;

    public static FamilyValidationSettings Load()
    {
        var settings = new FamilyValidationSettings();
        try
        {
            if (!File.Exists(FilePath))
            {
                return settings;
            }

            XElement? root = XDocument.Load(FilePath).Root;
            if (root is null)
            {
                return settings;
            }

            settings.Login = root.Element(LoginName)?.Value.Trim() ?? string.Empty;
            string? package = root.Element(PackageNumberName)?.Value.Trim();
            settings.PackageNumber = int.TryParse(package, NumberStyles.Integer, CultureInfo.InvariantCulture, out int packageNumber) ? packageNumber : null;
            return settings;
        }
        catch (IOException)
        {
            return settings;
        }
        catch (System.Xml.XmlException)
        {
            return settings;
        }
    }

    public bool TrySave()
    {
        try
        {
            var root = new XElement(
                RootName,
                new XElement(PackageNumberName, PackageNumber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                new XElement(LoginName, Login));
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tmpPath = FilePath + ".tmp";
            new XDocument(root).Save(tmpPath);
            FileCleaner.MoveOver(tmpPath, FilePath);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
