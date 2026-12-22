using System.IO.Compression;
using System.Xml.Linq;
using FamilyAutoValidator.Core;
using Newtonsoft.Json;
using Xunit;

namespace OtherModules.Tests;

public sealed class FamilyValidationReportTests
{
    [Fact]
    public void SameNameUsesFamilyKindAndCategory()
    {
        FmFamilyEntry[] families =
        [
            Family("Same", "Doors", false, "Same"),
            Family("Same", "Walls", true, "Same"),
            Family("Same", "Floors", true, "Same"),
        ];
        Apply(families, """
            [
                {"family_name":"Same","revitCategoryName":"Floors","isTypeSize":true,"TypesInfo":[{"Name":"Same","Status":10}]},
                {"family_name":"Same","revitCategoryName":"Doors","isTypeSize":false,"TypesInfo":[{"Name":"Same","Status":5}]},
                {"family_name":"Same","revitCategoryName":"Walls","isTypeSize":true,"TypesInfo":[{"Name":"Same","Status":14}]}
            ]
            """);

        FmValidationSummary summary = FmSummaryCalculator.Compute(families);
        Assert.Equal(1, summary.FamilyErrorCount);
        Assert.Equal(1, summary.TypeSizeCount);
        Assert.Equal(0, summary.TypeSizeErrorCount);
    }

    [Theory]
    [InlineData("3240 ЖК Север", true)]
    [InlineData("3240_ЖК", true)]
    [InlineData("3240", true)]
    [InlineData("32401 ЖК", false)]
    [InlineData("ЖК 3240", false)]
    [InlineData(null, false)]
    public void ProjectNameMatchesCodeAtStart(string? name, bool expected)
    {
        Assert.Equal(expected, ProjectCodeResolver.NameStartsWithCode(name, 3240));
    }

    [Theory]
    [InlineData(0, "без проекта")]
    [InlineData(1, null)]
    [InlineData(2, "взят первый")]
    public void ProjectMatchProblemIsReportedUnlessExactlyOne(int count, string? expected)
    {
        FmProject[] matches = [.. Enumerable.Range(1, count).Select(i => new FmProject { ProjectName = $"3240 ЖК {i}" })];

        string? problem = ProjectCodeResolver.DescribeMatchProblem(3240, matches);

        if (expected is null)
        {
            Assert.Null(problem);
        }
        else
        {
            Assert.Contains(expected, problem);
        }
    }

    [Fact]
    public void UniqueNameWorksWhenResponseOmitsKindAndCategory()
    {
        FmFamilyEntry[] families = [Family("Wall", "Walls", true, "A")];
        Apply(families, """[{"family_name":"Wall","TypesInfo":[{"Name":"A","Status":10}]}]""");

        Assert.Equal(100d, FmSummaryCalculator.Compute(families).Percent);
    }

    [Theory]
    [InlineData(0, 100d, 3)]
    [InlineData(1, 0d, 2)]
    public void OutdatedTypeUsesUpdateRequirement(int required, double percent, int style)
    {
        FmFamilyEntry[] families = [Family("F", "Doors", false, "A")];
        Apply(families, $$"""[{"family_name":"F","TypesInfo":[{"Name":"A","Status":9,"must_update_status":{{required}}}]}]""");

        FmValidationSummary summary = FmSummaryCalculator.Compute(families);
        List<XlsxSheet> sheets = FmReportSheetsBuilder.BuildModelReport(new("Model", null, 1, DateTime.UnixEpoch, families, summary));
        Assert.Equal(percent, summary.Percent);
        Assert.Equal(style, sheets[0].Rows[7][3].Style);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(14)]
    public void NonErrorCodeDoesNotHideAnError(int code)
    {
        FmFamilyEntry[] families = [Family("F", "Doors", false, "A")];
        Apply(families, $$"""[{"family_name":"F","TypesInfo":[{"Name":"A","Status":{{code}}},{"Name":"A","Status":5}]}]""");

        FmValidationSummary summary = FmSummaryCalculator.Compute(families);
        List<XlsxSheet> sheets = FmReportSheetsBuilder.BuildModelReport(new("Model", null, 1, DateTime.UnixEpoch, families, summary));
        Assert.Equal(1, summary.FamilyErrorCount);
        Assert.Equal("Изменены значения параметров", Assert.Single(summary.Causes).Reason);
        Assert.Equal(2, sheets[0].Rows[7][3].Style);
    }

    [Fact]
    public void RepeatedReasonCountsEachTypeAndOneFamily()
    {
        FmFamilyEntry[] families = [Family("F", "Doors", false, "A", "B")];
        Apply(families, """
            [{"family_name":"F","TypesInfo":[{"Name":"A","Status":5},{"Name":"A","Status":5},{"Name":"B","Status":5}]}]
            """);

        FmCauseCount cause = Assert.Single(FmSummaryCalculator.Compute(families).Causes);
        Assert.Equal(1, cause.FamilyCount);
        Assert.Equal(2, cause.TypeSizeCount);
    }

    [Fact]
    public void XlsxReportOmitsInvalidXmlCharactersAndPreservesValidText()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
        try
        {
            const string text = "A\uFFFE\uFFFF\u0001\uD800&<\U0001F600";
            XlsxWriter.Write(path, [new("Report", [[new(text)]])]);

            using ZipArchive archive = ZipFile.OpenRead(path);
            using Stream sheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XElement cell = Assert.Single(XDocument.Load(sheet).Descendants(ns + "t"));
            Assert.Equal("A&<\U0001F600", cell.Value);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.tmp"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static FmFamilyEntry Family(string name, string category, bool system, params string[] typeNames)
    {
        return new FmFamilyEntry
        {
            FamilyName = name,
            RevitCategoryName = category,
            IsTypeSize = system,
            Types = [.. typeNames.Select(typeName => new FmTypeSize { Name = typeName })],
        };
    }

    private static void Apply(FmFamilyEntry[] families, string response)
    {
        FmResponseApplier.Apply(families, new FmValidationRequest
        {
            Families = JsonConvert.DeserializeObject<List<FmFamilyEntry>>(response),
        });
    }
}
