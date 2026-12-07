using System.Xml.Linq;

namespace ClashWorksModule.Core;

/// <summary>Reads the PartAtom XML Revit writes for a family file: one part per type of the family, named by its title.</summary>
internal static class ClashOpeningPartAtom
{
    private static readonly XNamespace AtomNamespace = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace PartNamespace = "urn:schemas-autodesk-com:partatom";

    /// <returns>The types of the family itself, sorted by name like the symbols of a loaded family; empty when there are none.</returns>
    public static string[] ReadTypeNames(XDocument partAtom) =>
        [.. (partAtom.Root?.Element(PartNamespace + "family")?.Elements(PartNamespace + "part") ?? Enumerable.Empty<XElement>())
            .Select(part => part.Element(AtomNamespace + "title")?.Value)
            .OfType<string>()
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)];
}
