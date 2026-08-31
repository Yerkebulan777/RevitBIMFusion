using ProjectParametersExportModule.Models;
using ProjectParametersExportModule.Services;
using System.Text;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class FopSerializerTests
{
    [Fact]
    public void SerializeWritesRevitFopWithStableGroupsAndParameters()
    {
        SharedParameterDefinition[] definitions = new[]
        {
            new SharedParameterDefinition(Guid.Parse("5dd0664d-7671-4885-a1db-98d29bf7e1df"), "Марка", "TEXT", string.Empty, "АР", true, "Идентификатор", true, false),
            new SharedParameterDefinition(Guid.Parse("0cc01196-d93b-4b2e-b0d0-1274773f1143"), "Длина", "LENGTH", string.Empty, "ОВ", false, string.Empty, false, true),
        };

        string result = FopSerializer.Serialize(definitions);

        const string expected = "# This is a Revit shared parameter file.\r\n"
            + "# Do not edit manually.\r\n"
            + "*META\tVERSION\tMINVERSION\r\n"
            + "META\t2\t1\r\n"
            + "*GROUP\tID\tNAME\r\n"
            + "GROUP\t1\tАР\r\n"
            + "GROUP\t2\tОВ\r\n"
            + "*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE\r\n"
            + "PARAM\t5dd0664d-7671-4885-a1db-98d29bf7e1df\tМарка\tTEXT\t\t1\t1\tИдентификатор\t1\t0\r\n"
            + "PARAM\t0cc01196-d93b-4b2e-b0d0-1274773f1143\tДлина\tLENGTH\t\t2\t0\t\t0\t1\r\n";

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("Имя\tпараметра", "Имя параметра")]
    [InlineData("Описание\r\nпараметра", "Описание параметра")]
    public void SerializeReplacesFopFieldDelimitersWithSpaces(string value, string expected)
    {
        var definition = new SharedParameterDefinition(Guid.Empty, value, "TEXT", string.Empty, "Группа", true, value, true, false);

        string result = FopSerializer.Serialize([definition]);

        Assert.DoesNotContain(value, result);
        Assert.Contains(expected, result);
    }

    [Fact]
    public void FileEncodingIsUtf16LittleEndianWithBom()
    {
        byte[] preamble = FopSerializer.FileEncoding.GetPreamble();

        Assert.Equal(new byte[] { 0xFF, 0xFE }, preamble);
        Assert.Equal(Encoding.Unicode.WebName, FopSerializer.FileEncoding.WebName);
    }
}
