using WixSharp;

namespace Installer;

internal static class FeatureLayout
{
    public static Dir Create(string payloadPath, string revitYear)
    {
        var manifest = Path.Combine(payloadPath, "RevitBIMFusion.addin");
        var assembly = Path.Combine(payloadPath, "RevitBIMFusion", "RevitBIMFusion.dll");
        if (!System.IO.File.Exists(manifest) || !System.IO.File.Exists(assembly))
        {
            throw new InvalidDataException($"Revit {revitYear} payload is missing the RevitBIMFusion manifest or assembly in '{payloadPath}'.");
        }

        var feature = new Feature
        {
            Id = "Addin",
            Name = $"RevitBIMFusion (Revit {revitYear})",
            Description = $"Устанавливает RevitBIMFusion для Revit {revitYear}.",
            AllowChange = false
        };

        var payload = new Files(feature, Path.Combine(payloadPath, "*.*"), path =>
            !Path.GetExtension(path).Equals(".addin", StringComparison.OrdinalIgnoreCase) &&
            !Path.GetExtension(path).Equals(".pdb", StringComparison.OrdinalIgnoreCase) &&
            !Path.GetExtension(path).Equals(".xml", StringComparison.OrdinalIgnoreCase))
        {
            OnProcess = file => file.AttributesDefinition = "DiskId=1"
        };
        var addin = new WixSharp.File(feature, manifest)
        {
            AttributesDefinition = "DiskId=2"
        };

        return new Dir(new Id("RevitAddins"), @"%AppDataFolder%\Autodesk\Revit\Addins",
            new Dir(new Id($"Addins{revitYear}"), revitYear, payload, addin));
    }
}
