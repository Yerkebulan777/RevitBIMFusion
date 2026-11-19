using CommonUtils.Helpers;
using System.Text;
using Xunit;

namespace AutoDimensionModule.Tests;

public class StringHelperTests
{
    [Fact]
    public void BuildSheetExportNameIncludesSectionNumberAndName()
    {
        string name = StringHelper.BuildSheetExportName("ARC", "АР-01", "План 1 этажа");

        Assert.Equal("Лист-ARC-АР-01 - План 1 этажа", name);
    }

    [Fact]
    public void PickProjectSectionValueSkipsBlankDuplicate()
    {
        string? value = StringHelper.PickProjectSectionValue(
            [("BI_штамп_раздел_проекта", " "), ("BI_штамп_раздел_проекта", " АР ")]);

        Assert.Equal("АР", value);
    }

    [Fact]
    public void PickProjectSectionValuePrefersExactParameterName() =>
        Assert.Equal("АР", StringHelper.PickProjectSectionValue(
            [("Annotation раздел проекта", "Описание"), ("BI_штамп_раздел_проекта", "АР")]));

    [Fact]
    public void PickProjectSectionValueIsStableRegardlessOfInputOrder()
    {
        (string, string?)[] parameters = [("Б раздел проект", "2"), ("А раздел проект", "1")];

        Assert.Equal("1", StringHelper.PickProjectSectionValue(parameters));
        Assert.Equal("1", StringHelper.PickProjectSectionValue(parameters.AsEnumerable().Reverse()));
    }

    [Fact]
    public void LongSectionValueKeepsSheetNumberInExportName()
    {
        string section = StringHelper.PickProjectSectionValue([("раздел проект", new string('Р', 200))])!;
        string name = StringHelper.BuildSheetExportName(section, "АР-01", "План");

        Assert.Equal(30, section.Length);
        Assert.Contains("АР-01", name);
    }

    [Fact]
    public void PickProjectSectionValueIgnoresCase() =>
        Assert.Equal("КР", StringHelper.PickProjectSectionValue([("РАЗДЕЛ ПРОЕКТА", "КР")]));

    [Fact]
    public void PickProjectSectionValueRequiresBothWords() =>
        Assert.Null(StringHelper.PickProjectSectionValue([("Имя проекта", "X"), ("Раздел", "Y")]));

    [Fact]
    public void PickProjectSectionValueReturnsNullWhenNoneFilled() =>
        Assert.Null(StringHelper.PickProjectSectionValue([("раздел проект", null)]));

    [Fact]
    public void BuildSheetExportNameLimitsResultTo100Characters()
    {
        string name = StringHelper.BuildSheetExportName("ARC", "АР-01", $"{new string('ы', 200)} Конец");

        Assert.True(name.Length <= 100, $"length={name.Length}");
        Assert.EndsWith("...", name);
    }

    [Fact]
    public void BuildSheetExportNamePreservesCyrillicAndRemovesUnsafeCharacters()
    {
        string name = StringHelper.BuildSheetExportName("ARC", "АР,0=1", "Пла\"н\u200Bтест");

        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        string roundTripped = Encoding.UTF8.GetString(utf8);

        Assert.Equal("Лист-ARC-АР01 - Плантест", name);
        Assert.Equal(name, roundTripped);
        Assert.DoesNotContain(',', name);
        Assert.DoesNotContain('=', name);
        Assert.DoesNotContain('"', name);
        Assert.DoesNotContain('\u200B', name);
    }

    [Fact]
    public void TrimUserNameSuffixStripsUnderscoreSuffix()
    {
        string name = StringHelper.TrimUserNameSuffix("Общая модель_Иванов", "Иванов");

        Assert.Equal("Общая модель", name);
    }

    [Fact]
    public void TrimUserNameSuffixIgnoresCase() => Assert.Equal("Общая модель", StringHelper.TrimUserNameSuffix("Общая модель_ivanov", "Ivanov"));

    [Fact]
    public void TrimUserNameSuffixKeepsNameWhenNoSuffix()
    {
        Assert.Equal("Общая модель", StringHelper.TrimUserNameSuffix("Общая модель", "Иванов"));
        Assert.Equal("Общая модель_Петров", StringHelper.TrimUserNameSuffix("Общая модель_Петров", "Иванов"));
    }

    [Fact]
    public void TrimUserNameSuffixKeepsNameWhenUserIsEmpty()
    {
        Assert.Equal("Общая модель_Иванов", StringHelper.TrimUserNameSuffix("Общая модель_Иванов", null));
        Assert.Equal("Общая модель_Иванов", StringHelper.TrimUserNameSuffix("Общая модель_Иванов", "  "));
    }

    [Fact]
    public void NormalizeLengthCutsAtLastSpaceWithEllipsis()
    {
        string text = "слово1 слово2 слово3";

        string normalized = text.NormalizeLength(14);

        Assert.Equal("слово1...", normalized);
    }

    [Fact]
    public void NormalizeLengthHardCutWhenNoSpace()
    {
        string text = new('а', 50);

        string normalized = text.NormalizeLength(10);

        Assert.Equal(10, normalized.Length);
        Assert.EndsWith("...", normalized);
    }
}
