using ProjectParametersExportModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class FamilyTypeDataCategoryReaderTests
{
    [Fact]
    public void ReadReturnsDataCategoryOnlyForFamilyTypeParameters()
    {
        string filePath = Path.GetTempFileName();
        const string familyGuid = "5dd0664d-7671-4885-a1db-98d29bf7e1df";
        const string textGuid = "0cc01196-d93b-4b2e-b0d0-1274773f1143";

        try
        {
            File.WriteAllText(filePath,
                "*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\r\n"
                + $"PARAM\t{familyGuid}\tМебель\tFAMILYTYPE\t-2000080\t1\t1\r\n"
                + $"PARAM\t{textGuid}\tМарка\tTEXT\t\t1\t1\r\n");

            IReadOnlyDictionary<Guid, string> result = FamilyTypeDataCategoryReader.Read(filePath);

            Assert.Equal("-2000080", result[Guid.Parse(familyGuid)]);
            Assert.DoesNotContain(Guid.Parse(textGuid), result.Keys);
        }
        finally
        {
            File.Delete(filePath);
        }
    }
}
