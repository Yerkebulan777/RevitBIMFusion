using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashOpeningWorkflowTests
{
    [Fact]
    public void SettingsResolveModeAndClearancesByServiceKind()
    {
        var defaults = new ClashOpeningSettings();

        Assert.Equal(ClashOpeningMode.Opening, defaults.ResolveMode(hostIsLocal: true));
        Assert.Equal(ClashOpeningMode.Task, defaults.ResolveMode(hostIsLocal: false));
        Assert.Equal(50, defaults.GetClearanceMm(ClashOpeningServiceKind.Pipe));
        Assert.Equal(75, defaults.GetClearanceMm(ClashOpeningServiceKind.Duct));
        Assert.Equal(50, defaults.GetClearanceMm(ClashOpeningServiceKind.Tray));

        ClashOpeningSettings taskOnly = defaults with { LocalHostMode = ClashOpeningMode.Task };
        Assert.Equal(ClashOpeningMode.Task, taskOnly.ResolveMode(hostIsLocal: true));
        Assert.Equal(ClashOpeningMode.Task, taskOnly.ResolveMode(hostIsLocal: false));
    }

    [Fact]
    public void SettingsRoundTripAndSanitizeOutOfRangeValues()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ClashOpeningTests_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "ClashOpening.xml");
        try
        {
            var settings = new ClashOpeningSettings(
                PipeClearanceMm: -10,
                DuctClearanceMm: 90,
                TrayClearanceMm: 40,
                SizeStepMm: 0,
                ElevationStepMm: 10,
                MergeGapMm: 200,
                LocalHostMode: ClashOpeningMode.Task,
                WallSymbolName: "ОВ",
                FloorSymbolName: "ВК",
                AutoResolveAfterCreate: true);

            settings.Save(filePath);
            ClashOpeningSettings loaded = ClashOpeningSettings.Load(filePath);

            Assert.Equal(0, loaded.PipeClearanceMm);
            Assert.Equal(90, loaded.DuctClearanceMm);
            Assert.Equal(40, loaded.TrayClearanceMm);
            Assert.Equal(1, loaded.SizeStepMm);
            Assert.Equal(10, loaded.ElevationStepMm);
            Assert.Equal(200, loaded.MergeGapMm);
            Assert.Equal(ClashOpeningMode.Task, loaded.LocalHostMode);
            Assert.Equal("ОВ", loaded.WallSymbolName);
            Assert.Equal("ВК", loaded.FloorSymbolName);
            Assert.True(loaded.AutoResolveAfterCreate);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SymbolSelectorMatchesPreferredOrDisciplineAndFallsBackAlphabetically()
    {
        string[] symbols = ["ВК", "ОВ", "ЭОМ"];

        string? preferred = ClashOpeningSymbolSelector.Select(
            symbols,
            new ClashOpeningSymbolContext("ЭОМ", ClashOpeningServiceKind.Duct, "Project_OV", null));
        Assert.Equal("ЭОМ", preferred);

        string? duct = ClashOpeningSymbolSelector.Select(
            symbols,
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Duct, "Project", null));
        Assert.Equal("ОВ", duct);

        string? heatingPipe = ClashOpeningSymbolSelector.Select(
            symbols,
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Pipe, "Project", "Т1 Отопление"));
        Assert.Equal("ОВ", heatingPipe);

        string? plumbingPipe = ClashOpeningSymbolSelector.Select(
            symbols,
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Pipe, "Project_VK", "В1"));
        Assert.Equal("ВК", plumbingPipe);

        string? tray = ClashOpeningSymbolSelector.Select(
            symbols,
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Tray, "Project", null));
        Assert.Equal("ЭОМ", tray);

        string? fallback = ClashOpeningSymbolSelector.Select(
            ["Тип_Б", "Тип_А"],
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Pipe, null, null));
        Assert.Equal("Тип_А", fallback);
    }

    [Fact]
    public void PresentationFormatsLabelsAndSummariesClearly()
    {
        Assert.Equal("Создать задание", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, ClashOpeningMode.Task));
        Assert.Equal("Вырезать отверстие", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, ClashOpeningMode.Opening));
        Assert.Equal("Обновить задание", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Update, ClashOpeningMode.Task));
        Assert.Equal("Обновить отверстие", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Update, ClashOpeningMode.Opening));
        Assert.Equal("Объединить задание", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Merge, ClashOpeningMode.Task));
        Assert.Equal("Объединить отверстие", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Merge, ClashOpeningMode.Opening));
        Assert.Equal("Задание актуально", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.AlreadyCurrent, ClashOpeningMode.Task));
        Assert.Equal("Отверстие актуально", ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.AlreadyCurrent, ClashOpeningMode.Opening));

        var wallSummary = new ClashOpeningSummaryInfo(
            ClashOpeningActionKind.Create,
            IsWall: true,
            WidthMm: 350,
            HeightMm: 250,
            ThicknessMm: 200,
            ElevationMm: 2450,
            LevelName: "Этаж 2",
            ClearanceMm: 75);
        Assert.Equal("Стена · 350 × 250 × 200 мм · низ +2450 мм · зазор 75 мм", ClashOpeningPresentation.FormatSummary(wallSummary));

        var floorMergeSummary = new ClashOpeningSummaryInfo(
            ClashOpeningActionKind.Merge,
            IsWall: false,
            WidthMm: 400,
            HeightMm: 400,
            ThicknessMm: 220,
            ElevationMm: 0,
            LevelName: "Этаж 2",
            ClearanceMm: 50,
            ExistingId: 12345,
            Warning: "выходит за край конструкции");
        Assert.Equal("Плита · 400 × 400 × 220 мм · Этаж 2 · объединение с ID 12345 · выходит за край конструкции", ClashOpeningPresentation.FormatSummary(floorMergeSummary));
    }

    [Fact]
    public void SymbolSelectorMatchesRussianWordStemsAndHandlesTiesAndEdgeLists()
    {
        Assert.Null(ClashOpeningSymbolSelector.Select(
            [],
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Pipe, null, null)));

        Assert.Equal("Единственный", ClashOpeningSymbolSelector.Select(
            ["Единственный"],
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Duct, null, null)));

        string[] wordSymbols = ["Водоснабжение", "Вентиляция", "Электрика"];
        Assert.Equal("Вентиляция", ClashOpeningSymbolSelector.Select(
            wordSymbols,
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Duct, null, null)));
        Assert.Equal("Водоснабжение", ClashOpeningSymbolSelector.Select(
            wordSymbols,
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Pipe, null, "Хоз-питьевой водопровод")));
        Assert.Equal("Электрика", ClashOpeningSymbolSelector.Select(
            wordSymbols,
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Tray, null, "Кабельный лоток")));

        string? heatingStem = ClashOpeningSymbolSelector.Select(
            ["Канализация", "Теплоснабжение"],
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Pipe, null, "Отопление"));
        Assert.Equal("Теплоснабжение", heatingStem);

        string? tieBroken = ClashOpeningSymbolSelector.Select(
            ["ОВ_Б", "ОВ_А"],
            new ClashOpeningSymbolContext(null, ClashOpeningServiceKind.Duct, null, null));
        Assert.Equal("ОВ_А", tieBroken);
    }

    [Fact]
    public void SettingsLoadFallsBackOnMissingMalformedWrongRootAndInvalidValues()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ClashOpeningInvalidTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string missingPath = Path.Combine(tempDir, "missing.xml");
            Assert.Equal(new ClashOpeningSettings(), ClashOpeningSettings.Load(missingPath));

            string malformedPath = Path.Combine(tempDir, "malformed.xml");
            File.WriteAllText(malformedPath, "<ClashOpeningSettings><PipeClearanceMm>50");
            Assert.Equal(new ClashOpeningSettings(), ClashOpeningSettings.Load(malformedPath));

            string wrongRootPath = Path.Combine(tempDir, "wrongroot.xml");
            File.WriteAllText(wrongRootPath, "<OtherRoot><PipeClearanceMm>999</PipeClearanceMm></OtherRoot>");
            Assert.Equal(new ClashOpeningSettings(), ClashOpeningSettings.Load(wrongRootPath));

            string invalidValuesPath = Path.Combine(tempDir, "invalidvalues.xml");
            File.WriteAllText(invalidValuesPath, """
                <ClashOpeningSettings>
                  <PipeClearanceMm>NaN</PipeClearanceMm>
                  <DuctClearanceMm>Infinity</DuctClearanceMm>
                  <TrayClearanceMm>50000</TrayClearanceMm>
                  <SizeStepMm>0</SizeStepMm>
                  <LocalHostMode>999</LocalHostMode>
                </ClashOpeningSettings>
                """);
            ClashOpeningSettings loaded = ClashOpeningSettings.Load(invalidValuesPath);
            Assert.Equal(0, loaded.PipeClearanceMm);
            Assert.Equal(0, loaded.DuctClearanceMm);
            Assert.Equal(10_000, loaded.TrayClearanceMm);
            Assert.Equal(1, loaded.SizeStepMm);
            Assert.Equal(ClashOpeningMode.Opening, loaded.LocalHostMode);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PresentationFormatsNegativeZeroUpdateAndAlreadyCurrentSummaries()
    {
        var tinyNegative = new ClashOpeningSummaryInfo(
            ClashOpeningActionKind.Create, IsWall: true,
            300, 200, 200, ElevationMm: -0.2, LevelName: "Этаж 1", ClearanceMm: 50);
        Assert.Equal("Стена · 300 × 200 × 200 мм · низ +0 мм · зазор 50 мм", ClashOpeningPresentation.FormatSummary(tinyNegative));

        var negative = new ClashOpeningSummaryInfo(
            ClashOpeningActionKind.Update, IsWall: true,
            300, 200, 200, ElevationMm: -150, LevelName: "Этаж 1", ClearanceMm: 50, ExistingId: 777);
        Assert.Equal("Стена · 300 × 200 × 200 мм · низ -150 мм · обновление ID 777", ClashOpeningPresentation.FormatSummary(negative));

        var current = new ClashOpeningSummaryInfo(
            ClashOpeningActionKind.AlreadyCurrent, IsWall: false,
            400, 400, 220, ElevationMm: 0, LevelName: "Этаж 2", ClearanceMm: 50, ExistingId: 888);
        Assert.Equal("Плита · 400 × 400 × 220 мм · Этаж 2 · уже есть, ID 888", ClashOpeningPresentation.FormatSummary(current));
    }

    [Fact]
    public void TaskFamiliesNameTheBundledAndGloryHoleFamiliesPerHostKind()
    {
        Assert.Equal(
            ["Задание на отверстие", "Пересечение_Стена_Прямоугольное", "Пересечение_Стена_Круглое"],
            ClashOpeningTaskFamilies.Names(isWall: true));
        Assert.Equal(
            ["Задание на отверстие", "Пересечение_Плита_Прямоугольное", "Пересечение_Плита_Круглое"],
            ClashOpeningTaskFamilies.Names(isWall: false));
        Assert.Equal("Пересечение_Стена_Прямоугольное", ClashOpeningTaskFamilies.LegacyName(isWall: true));
        Assert.Equal("Пересечение_Плита_Прямоугольное", ClashOpeningTaskFamilies.LegacyName(isWall: false));
    }

    [Fact]
    public void FoundTaskKeepsItsTypeUnlessTheSavedChoiceExistsInItsFamily()
    {
        string[] types = ["ВК", "ОВ", "ЭОМ"];

        Assert.Equal("ЭОМ", ClashOpeningSymbolSelector.KeepOrPreferred("ВК", "ЭОМ", types));
        Assert.Equal("ЭОМ", ClashOpeningSymbolSelector.KeepOrPreferred("ВК", "эом", types));
        Assert.Equal("ВК", ClashOpeningSymbolSelector.KeepOrPreferred("ВК", "Сеть", types));
        Assert.Equal("ВК", ClashOpeningSymbolSelector.KeepOrPreferred("ВК", "  ", types));
    }

    [Fact]
    public void OnlyGloryHoleRoundFamiliesAreRound()
    {
        Assert.True(ClashOpeningTaskFamilies.IsRound("Пересечение_Стена_Круглое"));
        Assert.True(ClashOpeningTaskFamilies.IsRound("Пересечение_Плита_Круглое"));
        Assert.False(ClashOpeningTaskFamilies.IsRound(ClashOpeningTaskFamilies.BundledName));
        Assert.False(ClashOpeningTaskFamilies.IsRound("Пересечение_Стена_Прямоугольное"));
        Assert.False(ClashOpeningTaskFamilies.IsRound("Проём"));
    }
}
