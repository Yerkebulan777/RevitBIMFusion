using System.Xml.Linq;
using Installer;
using WixSharp;
using WixSharp.CommonTasks;
using WixSharp.Controls;

if (args is not [var payloadPath, var sourcePath, var productName, var productVersion, var revitYear, var upgradeCode])
{
    throw new ArgumentException("Expected the publish directory, WiX source path, product name, version, Revit year and upgrade code.");
}

var source = new FileInfo(sourcePath);
source.Directory!.Create();
var icons = Path.Combine(AppContext.BaseDirectory, "Resources", "Icons");

var project = new Project
{
    Name = $"{productName} (Revit {revitYear})",
    GUID = Guid.Parse(upgradeCode),
    ProductId = Guid.NewGuid(),
    Version = Version.Parse(productVersion),
    Platform = Platform.x64,
    Scope = InstallScope.perUser,
    Language = "ru-RU",
    ReinstallMode = null,
    UI = WUI.WixUI_FeatureTree,
    MajorUpgrade = new MajorUpgrade
    {
        AllowSameVersionUpgrades = true,
        DowngradeErrorMessage = "!(loc.DowngradeError)",
        Schedule = UpgradeSchedule.afterInstallInitialize
    },
    BannerImage = Path.Combine(icons, "BannerImage.png"),
    BackgroundImage = Path.Combine(icons, "BackgroundImage.png"),
    ControlPanelInfo =
    {
        Manufacturer = "RevitBIMFusion",
        ProductIcon = Path.Combine(icons, "ShellIcon.ico")
    },
    Dirs = [FeatureLayout.Create(payloadPath, revitYear)],
    Properties =
    [
        new Property("ARPNOMODIFY", "1"),
        new Property("ARPNOREPAIR", "1"),
        new Property("MSIRESTARTMANAGERCONTROL", "Disable")
    ]
};

project.RemoveDialogsBetween(NativeDialogs.WelcomeDlg, NativeDialogs.CustomizeDlg);
project.WixSourceGenerated += document =>
{
    var package = document.Root!.Elements().Single();
    var wix = package.Name.Namespace;
    XNamespace util = "http://wixtoolset.org/schemas/v4/wxs/util";

    package.SetAttributeValue("Codepage", 1251);
    package.Element(wix + "SummaryInformation")!.SetAttributeValue("Codepage", 1251);

    // Windows Installer installs cabinets in disk order. Publish the manifest after the DLLs.
    var payloadCabinet = package.Element(wix + "Media")!;
    payloadCabinet.SetAttributeValue("Cabinet", "payload.cab");
    payloadCabinet.SetAttributeValue("EmbedCab", "yes");
    payloadCabinet.SetAttributeValue("CompressionLevel", "high");
    var manifestCabinet = new XElement(payloadCabinet);
    manifestCabinet.SetAttributeValue("Id", 2);
    manifestCabinet.SetAttributeValue("Cabinet", "addin.cab");
    payloadCabinet.AddAfterSelf(manifestCabinet);

    // Preserve the previous component identities and leave shared Revit directories in place.
    var feature = package.Element(wix + "Feature")!;
    foreach (var component in package.Descendants(wix + "Component").ToArray())
    {
        if (component.Element(wix + "File") is not null)
        {
            component.SetAttributeValue("Guid", "*");
            component.Elements(wix + "RemoveFolder").Remove();
            continue;
        }

        var id = (string?)component.Attribute("Id");
        feature.Elements(wix + "ComponentRef").Where(reference => (string?)reference.Attribute("Id") == id).Remove();
        component.Remove();
    }

    feature.Add(new XElement(wix + "ComponentGroupRef", new XAttribute("Id", "ProductRegistry")));
    package.Add(
        new XElement(wix + "SetProperty",
            new XAttribute("Id", "ADDINBINDIR"),
            new XAttribute("Value", $@"[AppDataFolder]Autodesk\Revit\Addins\{revitYear}\RevitBIMFusion"),
            new XAttribute("Before", "CostInitialize")),
        new XElement(util + "CloseApplication",
            new XAttribute("Id", "CloseRevit"),
            new XAttribute("Target", "Revit.exe"),
            new XAttribute("Description", "!(loc.CloseRevit)"),
            new XAttribute("PromptToContinue", "yes"),
            new XAttribute("RebootPrompt", "no")));
};

Compiler.EmitRelativePaths = false;
AutoElements.DisableAutoUserProfileRegistry = true;
AutoElements.SupportEmptyDirectories = CompilerSupportState.Disabled;
Compiler.BuildWxs(project, source.FullName, Compiler.OutputType.MSI);
