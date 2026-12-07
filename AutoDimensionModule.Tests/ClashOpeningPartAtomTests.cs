using System.Xml.Linq;
using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashOpeningPartAtomTests
{
    // A family file's PartAtom as Revit writes it: the family's types follow its variation count, one part each.
    private const string ThreeTypes = """
        <?xml version="1.0" encoding="UTF-8"?>
        <entry xmlns="http://www.w3.org/2005/Atom" xmlns:A="urn:schemas-autodesk-com:partatom">
          <title>Пересечение_Стена_Прямоугольное</title>
          <A:taxonomy><term>adsk:revit</term><label>Autodesk Revit</label></A:taxonomy>
          <A:features><A:feature><A:title>Family Parameters</A:title></A:feature></A:features>
          <A:family type="user">
            <A:variationCount>3</A:variationCount>
            <A:part type="user"><title>ЭОМ</title><A:description>ignored</A:description></A:part>
            <A:part type="user"><title>ОВ</title></A:part>
            <A:part type="user"><title>ВК</title></A:part>
          </A:family>
        </entry>
        """;

    private const string EntryWithoutFamily = """
        <entry xmlns="http://www.w3.org/2005/Atom" xmlns:A="urn:schemas-autodesk-com:partatom">
          <title>Задание на отверстие</title>
        </entry>
        """;

    [Fact]
    public void TypeNamesAreTheTitlesOfTheFamilyPartsSortedByName()
    {
        string[] names = ClashOpeningPartAtom.ReadTypeNames(XDocument.Parse(ThreeTypes));

        Assert.Equal(["ВК", "ОВ", "ЭОМ"], names);
    }

    [Fact]
    public void TheFamilyNameAndAPartWithoutTitleAreNotTypes()
    {
        string withoutTitle = ThreeTypes.Replace("<title>ОВ</title>", string.Empty);

        Assert.Equal(["ВК", "ЭОМ"], ClashOpeningPartAtom.ReadTypeNames(XDocument.Parse(withoutTitle)));
    }

    [Fact]
    public void AnEntryWithoutAFamilyGivesNoTypes()
    {
        Assert.Empty(ClashOpeningPartAtom.ReadTypeNames(XDocument.Parse(EntryWithoutFamily)));
    }
}
