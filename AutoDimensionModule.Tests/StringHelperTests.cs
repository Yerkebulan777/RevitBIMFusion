using CommonUtils.Helpers;
using System.Text;
using Xunit;

namespace AutoDimensionModule.Tests;

public class StringHelperTests
{
    [Fact]
    public void BuildSheetExportNameFollowsStandard()
    {
        string name = StringHelper.BuildSheetExportName("Проект123", "АР-01", "План 1 этажа");

        Assert.Equal("Проект123 - Лист-АР-01 - План 1 этажа", name);
    }

    [Fact]
    public void BuildSheetExportNameIgnoresRevitFileNameLongerThan25Chars()
    {
        string longFileName = new('x', 26);

        string name = StringHelper.BuildSheetExportName(longFileName, "АР-01", "План");

        Assert.Equal("Лист-АР-01 - План", name);
    }

    [Fact]
    public void BuildSheetExportNameTruncatesTo125ByLastSpace()
    {
        string sheetName = new('ы', 200);
        string longFileName = new('x', 25);

        string name = StringHelper.BuildSheetExportName(longFileName, "АР-01", $"{sheetName} Конец");

        // Последний пробел до 122-го символа — внутри префикса "Лист-АР-01 - "; итог ≤ 125.
        Assert.True(name.Length <= 125, $"length={name.Length}");
        Assert.EndsWith("...", name);
    }

    [Fact]
    public void BuildSheetExportNameStripsAutodeskWindowsAndNonUtf8Chars()
    {
        // ',' '=' — Autodesk; '"' — Windows; '\u200B' (ZWSP) — Format-категория; '\uDC00' — lone surrogate.
        string name = StringHelper.BuildSheetExportName("Проект", "АР,0=1", "Пла\"н\u200Bте\uDC00ст");

        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        string roundTripped = Encoding.UTF8.GetString(utf8);

        Assert.Equal(name, roundTripped); // UTF-8 roundtrip без потерь — нет lone-суррогатов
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
    public void TrimUserNameSuffixIgnoresCase()
    {
        Assert.Equal("Общая модель", StringHelper.TrimUserNameSuffix("Общая модель_ivanov", "Ivanov"));
    }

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
    public void BuildExportFileNamePrefersCentralModelPath()
    {
        string name = StringHelper.BuildExportFileName(
            @"C:\Local\Общая модель_Иванов.rvt",
            @"\\Server\Проект\Общая модель.rvt",
            "Иванов");

        Assert.Equal("Общая модель", name);
    }

    [Fact]
    public void BuildExportFileNameFallsBackToLocalNameWithoutUserName()
    {
        Assert.Equal("Общая модель", StringHelper.BuildExportFileName(@"C:\Local\Общая модель_Иванов.rvt", null, "Иванов"));
        Assert.Equal("Общая модель", StringHelper.BuildExportFileName(@"C:\Local\Общая модель_Иванов.rvt", "", "Иванов"));
    }

    [Fact]
    public void BuildExportFileNameKeepsNonSharedModelNameUntrimmed()
    {
        string name = StringHelper.BuildExportFileName(@"C:\Local\Проект_Иванов.rvt", @"C:\Local\Проект_Иванов.rvt", "Иванов");

        Assert.Equal("Проект_Иванов", name);
    }

    [Fact]
    public void NormalizeLengthCutsAtLastSpaceWithEllipsis()
    {
        string text = "слово1 слово2 слово3";

        string normalized = text.NormalizeLength(14);

        Assert.Equal("слово1...", normalized); // последний пробел до 14 → после "слово1"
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
