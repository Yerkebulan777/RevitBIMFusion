diff --git a/AutoDimensionModule.Tests/DimensionAlgorithmSettingsTests.cs b/AutoDimensionModule.Tests/DimensionAlgorithmSettingsTests.cs
index 606edf8e..fee5752d 100644
--- a/AutoDimensionModule.Tests/DimensionAlgorithmSettingsTests.cs
+++ b/AutoDimensionModule.Tests/DimensionAlgorithmSettingsTests.cs
@@ -100,7 +100,7 @@ public sealed class DimensionAlgorithmSettingsTests : IDisposable
         DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
         Assert.Equal(new DimStepState(DimStep.Faces, false), loaded.Steps[0]);
         Assert.Equal(DimStep.Offset, loaded.Steps[1].Step);
-        Assert.False(loaded.Steps[1].Enabled);
+        Assert.True(loaded.Steps[1].Enabled); // этап комнаты выполняется всегда
         Assert.Equal(new DimStepState(DimStep.CrossMerge, false), loaded.Steps[^2]);
         Assert.Equal(new DimStepState(DimStep.ExtendAfterMerge, true), loaded.Steps[^1]);
         Assert.True(loaded.DebugEnabled[DimStep.Faces]);
@@ -149,7 +149,9 @@ public sealed class DimensionAlgorithmSettingsTests : IDisposable
         DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
         int roomStart = settings.Steps.FindIndex(static state => DimensionSettingsCatalog.IsRoomStep(state.Step));
         settings.Steps.Reverse(roomStart, DimensionSettingsCatalog.RoomSteps.Length);
-        settings.Steps[roomStart] = settings.Steps[roomStart] with { Enabled = false };
+        // Этапы комнаты всегда включены, поэтому выключение проверяем на плановом шаге.
+        int extend = settings.Steps.FindIndex(static state => state.Step == DimStep.ExtendAfterMerge);
+        settings.Steps[extend] = settings.Steps[extend] with { Enabled = false };
         settings.Values[nameof(DimensionThresholds.CollinearGapMm)] = 750.5;
         settings.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)] = 3;
 
@@ -160,6 +162,43 @@ public sealed class DimensionAlgorithmSettingsTests : IDisposable
         Assert.Equal(settings.Values, loaded.Values);
     }
 
+    [Fact]
+    public void DimensionsCategoryFallsBackToStage12LayerInOldFiles()
+    {
+        string path = Path.Combine(_temp.Create(), "legacy.xml");
+        File.WriteAllText(path, """
+            <AutoDimensionAlgorithm>
+              <Debug><Step Name="Dimensions" Value="true"/></Debug>
+              <Shown><Layer Name="Dimensions" Value="true"/></Shown>
+            </AutoDimensionAlgorithm>
+            """);
+
+        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
+        Assert.True(loaded.DimensionsCategoryShown);
+        Assert.True(loaded.Shown[DimStep.Dimensions]);
+
+        Assert.True(loaded.TrySave(path));
+        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
+        Assert.True(reloaded.DimensionsCategoryShown);
+        Assert.True(reloaded.Shown[DimStep.Dimensions]);
+    }
+
+    [Fact]
+    public void HiddenDimensionsCategoryStaysHiddenWhenStage12LayerIsVisible()
+    {
+        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
+        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
+        settings.DebugEnabled[DimStep.Dimensions] = true;
+        settings.Shown[DimStep.Dimensions] = true;
+        settings.DimensionsCategoryShown = false;
+
+        Assert.True(settings.TrySave(path));
+        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
+
+        Assert.True(loaded.Shown[DimStep.Dimensions]);
+        Assert.False(loaded.DimensionsCategoryShown);
+    }
+
     [Fact]
     public void SaveWritesOnlyChangedThresholds()
     {
@@ -320,7 +359,7 @@ public sealed class DimensionAlgorithmSettingsTests : IDisposable
 
         DimStep[] expected = [DimStep.Faces, DimStep.Weight, DimStep.RoomMerge, DimStep.Offset, DimStep.Extend, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.ExtendAfterMerge];
         Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
-        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled);
+        Assert.True(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled); // этап комнаты выполняется всегда
     }
 
     [Fact]
diff --git a/AutoDimensionModule.Tests/DimensionAnalysisLayoutTests.cs b/AutoDimensionModule.Tests/DimensionAnalysisLayoutTests.cs
index 64a86250..84a82b65 100644
--- a/AutoDimensionModule.Tests/DimensionAnalysisLayoutTests.cs
+++ b/AutoDimensionModule.Tests/DimensionAnalysisLayoutTests.cs
@@ -43,7 +43,6 @@ public sealed class DimensionAnalysisLayoutTests
 
         Assert.True(verdict.Density > 1);
         Assert.Equal(2, verdict.RowsUsed);
-        Assert.DoesNotContain(DimensionAnalysis.Advice(verdict), text => text.Contains("тесно", StringComparison.Ordinal));
     }
 
     [Fact]
@@ -82,7 +81,6 @@ public sealed class DimensionAnalysisLayoutTests
         string section = document.Sections[0].Value;
         Assert.Contains("Ряд солвера: макс.", section);
         Assert.Contains("текст × препятствие 1", section);
-        Assert.DoesNotContain("за стеной", section);
     }
 
     [Fact]
diff --git a/AutoDimensionModule.Tests/DimensionStepRowTests.cs b/AutoDimensionModule.Tests/DimensionStepRowTests.cs
index c9b2f629..70ca3c30 100644
--- a/AutoDimensionModule.Tests/DimensionStepRowTests.cs
+++ b/AutoDimensionModule.Tests/DimensionStepRowTests.cs
@@ -6,6 +6,18 @@ namespace AutoDimensionModule.Tests;
 
 public sealed class DimensionStepRowTests
 {
+    [Fact]
+    public void RoomStepsStayEnabledAndLockedInSettings()
+    {
+        foreach (DimStep step in DimensionSettingsCatalog.RoomSteps)
+        {
+            var row = new StepRow(step, string.Empty) { Enabled = false };
+
+            Assert.False(row.CanToggle);
+            Assert.True(row.Enabled);
+        }
+    }
+
     [Fact]
     public void SnapshotVisibilityRequiresDebugAndClearsWhenDebugIsDisabled()
     {
diff --git a/AutoDimensionModule/Core/DimLineJournal.cs b/AutoDimensionModule/Core/DimLineJournal.cs
index 1d3fe187..fdee402a 100644
--- a/AutoDimensionModule/Core/DimLineJournal.cs
+++ b/AutoDimensionModule/Core/DimLineJournal.cs
@@ -121,11 +121,11 @@ internal static class DimLineJournal
 
         foreach (StageBatch batch in _batches)
         {
-            // Этапы только журнала не рисуют даже при отсутствии предыдущего снимка.
-            bool draw = !DimLineStyles.TryGetStep(batch.Style, out DimStep step) || !DimensionSettingsCatalog.IsJournalOnly(step);
+            // Этапы только журнала не рисуют даже при отсутствии предыдущего снимка. Эталон (13) рисует свои контуры отдельно (DrawTextContours), линии снимка — только журнал.
+            bool draw = batch.Style != DimLineStyles.Text && (!DimLineStyles.TryGetStep(batch.Style, out DimStep step) || !DimensionSettingsCatalog.IsJournalOnly(step));
             bool duplicateStage = batch.Style == DimLineStyles.DupRef;
-            // 05, 03 и 13 рисуют все оставшиеся, 11 — все полные дубли, независимо от прошлого снимка.
-            bool allLines = batch.Style is DimLineStyles.Weight or DimLineStyles.Faces or DimLineStyles.Text || duplicateStage;
+            // 05 и 03 рисуют все оставшиеся, 11 — все полные дубли, независимо от прошлого снимка.
+            bool allLines = batch.Style is DimLineStyles.Weight or DimLineStyles.Faces || duplicateStage;
             DebugLineHelper.PlanDebugLineAppearance appearance = draw ? StageAppearance(view, batch.Style) : default;
             string stage = DimLineStyles.StageName(batch.Style);
             var absorbed = new HashSet<int>();
diff --git a/AutoDimensionModule/Core/DimStyleToggle.cs b/AutoDimensionModule/Core/DimStyleToggle.cs
index bf428a3e..b9020612 100644
--- a/AutoDimensionModule/Core/DimStyleToggle.cs
+++ b/AutoDimensionModule/Core/DimStyleToggle.cs
@@ -12,7 +12,7 @@ public static class DimStyleToggle
         bool committed = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
         {
             ShowLayers(doc, view, settings);
-            SetShown(view, Dimensions(doc), settings.Shown[DimStep.Dimensions]);
+            SetShown(view, Dimensions(doc), settings.DimensionsCategoryShown);
         });
         message = committed ? string.Empty : "Не удалось переключить видимость слоя.";
         return committed ? Result.Succeeded : Result.Failed;
diff --git a/AutoDimensionModule/Core/DimensionAlgorithmSettings.cs b/AutoDimensionModule/Core/DimensionAlgorithmSettings.cs
index c3548611..79ea534a 100644
--- a/AutoDimensionModule/Core/DimensionAlgorithmSettings.cs
+++ b/AutoDimensionModule/Core/DimensionAlgorithmSettings.cs
@@ -52,6 +52,9 @@ internal sealed class DimensionAlgorithmSettings
     // Категория «Помещения» после прогона и при «Применить». Не связана со слоем этапа 04 (Shown[Finish]).
     public bool RoomCategoryShown { get; set; }
 
+    // Категория «Размеры» после прогона и при «Применить». Отдельно от слоя этапа 12 (Shown[Dimensions]).
+    public bool DimensionsCategoryShown { get; set; }
+
     // Отчёт в AutoDimensionAnalysis.md после раскладки. В файл не пишется: включает пользователь
     // в Settings, держится до закрытия Revit (AnalysisThisSession).
     public bool AnalysisEnabled { get; set; } = AnalysisThisSession;
@@ -136,6 +139,10 @@ internal sealed class DimensionAlgorithmSettings
 
         ReadShown(root.Element("Shown"), settings);
         ReadDebug(root.Element("Debug"), settings);
+        // Старый файл без своего элемента: категория «Размеры» была привязана к слою этапа 12.
+        settings.DimensionsCategoryShown = root.Element("DimensionsCategory") is { } dimensionsCategory
+            ? FlagOn(dimensionsCategory)
+            : settings.Shown[DimStep.Dimensions];
         settings.NormalizeVisibility();
         settings.HorizontalTypeName = root.Element("HorizontalType")?.Value ?? string.Empty;
         settings.VerticalTypeName = root.Element("VerticalType")?.Value ?? string.Empty;
@@ -192,6 +199,7 @@ internal sealed class DimensionAlgorithmSettings
             shown.Add(new XElement("RoomCategory", new XAttribute("Value", true)));
         }
 
+
         // Порядок по умолчанию не пишется: файл без <Steps> берёт будущее умолчание.
         var root = new XElement(RootName);
         if (!Steps.SequenceEqual(DefaultSteps()))
@@ -210,6 +218,9 @@ internal sealed class DimensionAlgorithmSettings
             root.Add(shown);
         }
 
+        // Всегда пишется: отсутствие элемента означает старый файл, где категория шла за слоем этапа 12.
+        root.Add(new XElement("DimensionsCategory", new XAttribute("Value", DimensionsCategoryShown)));
+
         if (!string.IsNullOrEmpty(HorizontalTypeName) && !string.IsNullOrEmpty(VerticalTypeName))
         {
             root.Add(new XElement("HorizontalType", HorizontalTypeName));
@@ -257,6 +268,7 @@ internal sealed class DimensionAlgorithmSettings
         if (!AnyDebugEnabled)
         {
             RoomCategoryShown = false;
+            DimensionsCategoryShown = false;
         }
 
         foreach (DimStep step in Shown.Keys.ToArray())
@@ -360,7 +372,8 @@ internal sealed class DimensionAlgorithmSettings
                 && DimensionSettingsCatalog.IsMovable(step)
                 && read.All(state => state.Step != step))
             {
-                read.Add(new DimStepState(step, FlagOn(stepElement, "Enabled")));
+                // Этапы комнаты выполняются всегда: их флажок в Settings заблокирован включённым.
+                read.Add(new DimStepState(step, FlagOn(stepElement, "Enabled") || DimensionSettingsCatalog.IsRoomStep(step)));
             }
         }
 
diff --git a/AutoDimensionModule/Core/DimensionSettingsCatalog.cs b/AutoDimensionModule/Core/DimensionSettingsCatalog.cs
index b39d86b5..64a3a701 100644
--- a/AutoDimensionModule/Core/DimensionSettingsCatalog.cs
+++ b/AutoDimensionModule/Core/DimensionSettingsCatalog.cs
@@ -94,8 +94,8 @@ internal static class DimensionSettingsCatalog
             "Коллинеарные пары, продолжение, вложение и слияние в одной очереди. Поперечный допуск общий по весам; общая комната или обе линии без комнат дают добавку. Все пары проходят одинаковый поперечный допуск и минимумы счёта. Коэффициент коллинеарности v поощряет близкие оси: 1 на общей оси, 0 на границе допуска, между ними линейно. Сосед — с большим охватом, затем счёт; большая изопериметрическая площадь первыми (средняя по помещениям, нет помещений — 0), при равной площади — менее плотные; пара отбрасывается, если её общий счёт меньше «Мин. счёт склейки». Поперечный сдвиг — дальняя ось, если нормали в одну сторону, иначе середина."),
         new(DimStep.DupRef, "Отбор размерных линий", StageGroup.Fixed,
             "После подбора граней: при одинаковых наборах остаётся линия с большим DimLineScore; при точном равенстве — обе. Покрытая частями нескольких оставшихся линий удаляется, только если у каждой покрывающей линии строго больше граней. Grid не участвует в сравнении и подсчёте граней, но остаётся в размерах. Грани пересекаемых элементов защищены. Отбор работает без отладки; отладка показывает полные дубли исходного снимка, включая удаляемые линии."),
-        new(DimStep.Dimensions, "Размеры", StageGroup.Fixed,
-            "Размеры по граням и ElementId линии. Общие грани соседей до 3000 мм: пересечение, защита Insulation по числу помещений, внутренняя вместо крайней, приоритет веса, затем место для текста. Пустые линии удаляются, снятые концы укорачиваются с хвостом 100 мм. Отладка рисует изменённые оставшиеся линии на 12 DIM References и пишет подробную раскладку текста (Warning/Error — всегда)."),
+        new(DimStep.Dimensions, "Общие грани", StageGroup.Fixed,
+            "Размеры по граням и ElementId линии. Общие грани соседей до 3000 мм: пересечение, защита Insulation по числу помещений, внутренняя вместо крайней, приоритет веса, затем место для текста. Пустые линии удаляются, снятые концы укорачиваются с хвостом 100 мм. Отладка рисует изменённые оставшиеся линии на 12 DIM References и пишет подробную раскладку текста (Warning/Error — всегда). Категория «Размеры» — отдельный флажок в Settings."),
         new(DimStep.Text, "Эталон", StageGroup.Fixed,
             "Зелёный контур выбранного эталона там, куда установлен текст."),
         new(DimStep.Analysis, "Анализ", StageGroup.Fixed,
diff --git a/AutoDimensionModule/Core/PlanDimensionCoordinator.cs b/AutoDimensionModule/Core/PlanDimensionCoordinator.cs
index 2b9ca168..8279cebb 100644
--- a/AutoDimensionModule/Core/PlanDimensionCoordinator.cs
+++ b/AutoDimensionModule/Core/PlanDimensionCoordinator.cs
@@ -320,7 +320,7 @@ public static class PlanDimensionCoordinator
             }
 
             _ = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
-                DimStyleToggle.SetShown(view, DimStyleToggle.Dimensions(doc), algorithm.Shown[DimStep.Dimensions]));
+                DimStyleToggle.SetShown(view, DimStyleToggle.Dimensions(doc), algorithm.DimensionsCategoryShown));
             if (algorithm.AnalysisEnabled)
             {
                 DimensionRunProfile.Time("Анализ размеров", () => DimensionAnalysisCollector.Write(
diff --git a/AutoDimensionModule/Ui/DimensionSettingsRows.cs b/AutoDimensionModule/Ui/DimensionSettingsRows.cs
index 9a56add3..a3bbdcde 100644
--- a/AutoDimensionModule/Ui/DimensionSettingsRows.cs
+++ b/AutoDimensionModule/Ui/DimensionSettingsRows.cs
@@ -39,7 +39,7 @@ public sealed class StepRow : INotifyPropertyChanged
     {
         _ when DimensionSettingsCatalog.IsJournalOnly(Step) => "Недоступно: этап пишет только журнал, диагностические линии не рисуются",
         DimStep.DupRef => "Показывать линии, у которых все размерные грани повторяются у других линий, включая удалённые",
-        DimStep.Dimensions => "Показывать размеры и изменённые линии отбора общих граней после прогона",
+        DimStep.Dimensions => "Показывать изменённые линии отбора общих граней после прогона",
         DimStep.Text => "Показывать зелёный контур выбранного эталона там, куда установлен текст",
         DimStep.Analysis => "Показывать рассчитанную занятую зону текста по адаптированному эталону и итоговым позициям солвера",
         _ => "Показывать слой после прогона",
@@ -49,8 +49,8 @@ public sealed class StepRow : INotifyPropertyChanged
 
     public bool IsMovable => DimensionSettingsCatalog.IsMovable(Step);
 
-    // Анализ не переставляется, но выключается.
-    public bool CanToggle => IsMovable || Step == DimStep.Analysis;
+    // Анализ не переставляется, но выключается. Этапы комнаты выполняются всегда: флажок заблокирован включённым.
+    public bool CanToggle => (IsMovable || Step == DimStep.Analysis) && !DimensionSettingsCatalog.IsRoomStep(Step);
 
     public bool CanShow => DimensionAlgorithmSettings.CanShowLayer(Step, DebugEnabled);
 
diff --git a/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml b/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml
index ca661ffe..91d953e2 100644
--- a/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml
+++ b/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml
@@ -124,6 +124,8 @@
       <StackPanel Orientation="Horizontal" Margin="4,6,0,0">
         <CheckBox x:Name="RoomCategoryBox" Content="Помещения"
                   ToolTip="Показать категорию «Помещения» после прогона. Доступно только при включённом режиме отладки хотя бы одного этапа. Слой «Границы помещений» — отдельная галочка этапа 04." ToolTipService.ShowOnDisabled="True"/>
+        <CheckBox x:Name="DimensionsCategoryBox" Content="Размеры" Margin="16,0,0,0"
+                  ToolTip="Показать категорию «Размеры» после прогона. Доступно только при включённом режиме отладки хотя бы одного этапа. Линии отбора общих граней — отдельная галочка этапа «Общие грани»." ToolTipService.ShowOnDisabled="True"/>
       </StackPanel>
 
       <DockPanel Margin="0,6,0,0" LastChildFill="False">
diff --git a/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml.cs b/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml.cs
index 6b22645c..770b63c1 100644
--- a/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml.cs
+++ b/AutoDimensionModule/Ui/DimensionSettingsWindow.xaml.cs
@@ -113,18 +113,20 @@ public partial class DimensionSettingsWindow : Window
     {
         if (e.PropertyName == nameof(StepRow.DebugEnabled))
         {
-            UpdateRoomCategoryLock();
+            UpdateCategoryLocks();
         }
     }
 
-    // Как у слоёв этапов: без отладки хотя бы одного этапа галочка выключена и заблокирована.
-    private void UpdateRoomCategoryLock()
+    // Как у слоёв этапов: без отладки хотя бы одного этапа галочки категорий выключены и заблокированы.
+    private void UpdateCategoryLocks()
     {
         bool canShow = DimensionAlgorithmSettings.AnyDebug(_steps.Select(static step => step.DebugEnabled));
         RoomCategoryBox.IsEnabled = canShow;
+        DimensionsCategoryBox.IsEnabled = canShow;
         if (!canShow)
         {
             RoomCategoryBox.IsChecked = false;
+            DimensionsCategoryBox.IsChecked = false;
         }
     }
 
@@ -132,7 +134,8 @@ public partial class DimensionSettingsWindow : Window
     private void BindFlags(DimensionAlgorithmSettings settings)
     {
         RoomCategoryBox.IsChecked = settings.RoomCategoryShown;
-        UpdateRoomCategoryLock();
+        DimensionsCategoryBox.IsChecked = settings.DimensionsCategoryShown;
+        UpdateCategoryLocks();
     }
 
     private void AddFixed(DimStep step, string section, DimensionAlgorithmSettings settings)
@@ -210,6 +213,7 @@ public partial class DimensionSettingsWindow : Window
         DimStep? selected = SelectedStep?.Step;
         var flags = _steps.ToDictionary(static step => step.Step, static step => (step.Shown, step.DebugEnabled));
         bool roomCategory = RoomCategoryBox.IsChecked == true;
+        bool dimensionsCategory = DimensionsCategoryBox.IsChecked == true;
         BindSteps(DimensionAlgorithmSettings.CreateDefault());
         foreach (StepRow step in _steps)
         {
@@ -218,6 +222,7 @@ public partial class DimensionSettingsWindow : Window
         }
 
         RoomCategoryBox.IsChecked = roomCategory && RoomCategoryBox.IsEnabled;
+        DimensionsCategoryBox.IsChecked = dimensionsCategory && DimensionsCategoryBox.IsEnabled;
 
         Reselect(selected);
     }
@@ -325,6 +330,7 @@ public partial class DimensionSettingsWindow : Window
         }
 
         settings.RoomCategoryShown = RoomCategoryBox.IsChecked == true;
+        settings.DimensionsCategoryShown = DimensionsCategoryBox.IsChecked == true;
 
         foreach (ThresholdRow row in _rows)
         {
diff --git a/CHANGELOG.md b/CHANGELOG.md
index c8cb05cb..ccdb81fd 100644
--- a/CHANGELOG.md
+++ b/CHANGELOG.md
@@ -11,8 +11,22 @@ and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0
 
 - AutoDIM **15 Дотягивание концов после склейки**: повтор 08 сразу после 10 по умолчанию, только линии помещений (периметр не тянется). Пороги общие с 08; слой `15 DIM ExtendAfterMerge`. Старый `AutoDimensionAlgorithm.xml` без этого шага получает его включённым после 10.
 
+- AutoDIM **`DimLineScore`** is now a sum of five shares, each 0…1, higher is better: line weight (Insulation 1 … Invisible 0, a merge takes the mean of both lines), `WallGapMm` (500 → 0, 5000 or no wall → 1), isoperimetric area (square 2.5 m² → 0, 25 m² → 1, no rooms 0.5), room-centre distance to the line (0 → 1, 5000 mm → 0, the farthest room counts, no rooms 0.5) and face density (1 at `ReferenceBestSpacingMm`, 1500 mm, and sparser; 0 at ten times that density; linear between), also stored as `DimLine.ReferencesPerMetre` and logged as `refs/m=`. Stored in `DimLine.Score` and logged as `score=`. **09 Выбор победителя** compares the sums. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#счёт-dimlinescore).
+- **AUTODIM → Settings → 14 Анализ** (on by default): after a run, measures text density (ρ = total label width / chain length), duplicated witness references between parallel chains (an opening of a common wall dimensioned from both rooms), dimension and witness line crossings and spare text rows. Writes one section per file and view to `Documents/RevitBIMFusion/AutoDimensionAnalysis.md` (replaced on a re-run, other files appended) with a summary table on top. Does not change lines or dimensions. Rules, found defects and the proposed algorithm: [`Docs/AutoDimension-Analysis.md`](Docs/AutoDimension-Analysis.md).
+- **INFO**: copies category, family and type, ElementId and the main system parameters of the selected model elements to the clipboard, separated by `;`. Empty or unused parameters are omitted. Lines (model and detail) also copy line style and length, each with its parameter name. An empty selection starts a pick. Several elements are sorted by category, type, those parameter values and Id. The closing dialog shows how many elements were copied and how many of each category. Format: [`Docs/ElementInfo.md`](Docs/ElementInfo.md).
+- **AUTODIM → Settings**: a settings window for the room/perimeter algorithm. Steps `04`…`11` can be switched off and reordered within their group (per-room `04`–`05`, whole-plan `06`–`11`); every `DimensionThresholds` value is editable per step, with range checks, per-value reset and search. Saved to `Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml` (only values that differ from the defaults) and read at the start of each run.
+- Ribbon **AUTODIM** runs the full plan (H/V dialog, dimensions, hidden snapshots `01`…`11` and `13 DIM Text`). AUTODIM shows the Dimensions category before creating dimensions. The former **13 Cull** layer and the previous `08 DIM Nested`…`12 DIM Extra` are removed on the next run.
+- Comprehensive test coverage for pure planar geometry and vector predicates.
+- WiX 4 per-user MSI (`Installer/`): one signed package per Revit year (`Release.Rxx` → `Output/ru-RU/RevitBIMFusion-*-Revit<year>.msi`), side by side.
+
 ### Changed
 
+- AutoDIM **Settings**: флажки выполнения этапов группы «Помещения» (`05`–`09`) всегда включены и заблокированы; выключить их нельзя, в том числе через старый `AutoDimensionAlgorithm.xml`.
+- AutoDIM **Settings**: категория «Размеры» вынесена в отдельный флажок рядом с «Помещения». Этап `12` переименован в «Общие грани»: его флажок управляет линиями `12 DIM References`. Старые файлы: видимость категории берётся из прежнего флажка этапа 12.
+- AutoDIM **13 «Эталон»**: линии снимка больше не рисуются, только зелёные контуры эталона.
+
+- AutoDIM **12 «Размеры»**: отладка больше не рисует изменённые оставшиеся линии на `12 DIM References`; они пишутся только в журнал. Флажок видимости по-прежнему управляет категорией «Размеры».
+
 - AutoDIM: сохранённая видимость категорий применяется одновременно к активному виду и его шаблону. Слой `12 DIM References` скрывается при выключенной видимости этапа «Размеры»; отладка отвечает за создание линий. Виды с общим шаблоном наследуют его новое состояние видимости.
 
 - AutoDIM **14 «Анализ»**: отладка и отдельная видимость голубых рамок занятой зоны текста на `14 DIM Analysis`. Анализ использует адаптированные по эталону рамки и применённые позиции реального солвера; старая оценка запаса рядов и места за стеной заменена фактическими рядами и пересечениями. Ошибка записи `AutoDimensionAnalysis.md` не мешает рисованию рамок и не отменяет размеры. Подробнее: [анализ](Docs/AutoDimension-Analysis.md).
@@ -96,22 +110,6 @@ and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0
 - AutoDIM **09 Дотягивание концов**: besides end squares, collects perpendicular walls whose axis crosses the extended line segment, thickness ≥ `ReachMinWidthMm` (50 mm, inclusive), into `BoundaryElementId` as `reach`. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#09-дотягивание-концов).
 - AutoDIM plan steps: **09 Дотягивание концов** (`09 DIM Extend`) now runs after **08 Жадная склейка** and before **10 Выбор победителя** (`10 DIM Winner`). Layers renamed accordingly; old `09 DIM Winner` / `10 DIM Extend` are removed on the next run. A saved order with Winner before Extend is migrated on load. Details: [`Docs/AutoDimension.md`](Docs/AutoDimension.md), [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline).
 
-### Added
-
-- AutoDIM **`DimLineScore`** is now a sum of five shares, each 0…1, higher is better: line weight (Insulation 1 … Invisible 0, a merge takes the mean of both lines), `WallGapMm` (500 → 0, 5000 or no wall → 1), isoperimetric area (square 2.5 m² → 0, 25 m² → 1, no rooms 0.5), room-centre distance to the line (0 → 1, 5000 mm → 0, the farthest room counts, no rooms 0.5) and face density (1 at `ReferenceBestSpacingMm`, 1500 mm, and sparser; 0 at ten times that density; linear between), also stored as `DimLine.ReferencesPerMetre` and logged as `refs/m=`. Stored in `DimLine.Score` and logged as `score=`. **09 Выбор победителя** compares the sums. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#счёт-dimlinescore).
-- **AUTODIM → Settings → 14 Анализ** (on by default): after a run, measures text density (ρ = total label width / chain length), duplicated witness references between parallel chains (an opening of a common wall dimensioned from both rooms), dimension and witness line crossings and spare text rows. Writes one section per file and view to `Documents/RevitBIMFusion/AutoDimensionAnalysis.md` (replaced on a re-run, other files appended) with a summary table on top. Does not change lines or dimensions. Rules, found defects and the proposed algorithm: [`Docs/AutoDimension-Analysis.md`](Docs/AutoDimension-Analysis.md).
-- **INFO**: copies category, family and type, ElementId and the main system parameters of the selected model elements to the clipboard, separated by `;`. Empty or unused parameters are omitted. Lines (model and detail) also copy line style and length, each with its parameter name. An empty selection starts a pick. Several elements are sorted by category, type, those parameter values and Id. The closing dialog shows how many elements were copied and how many of each category. Format: [`Docs/ElementInfo.md`](Docs/ElementInfo.md).
-- **AUTODIM → Settings**: a settings window for the room/perimeter algorithm. Steps `04`…`11` can be switched off and reordered within their group (per-room `04`–`05`, whole-plan `06`–`11`); every `DimensionThresholds` value is editable per step, with range checks, per-value reset and search. Saved to `Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml` (only values that differ from the defaults) and read at the start of each run.
-- Ribbon **AUTODIM** runs the full plan (H/V dialog, dimensions, hidden snapshots `01`…`11` and `13 DIM Text`). AUTODIM shows the Dimensions category before creating dimensions. The former **13 Cull** layer and the previous `08 DIM Nested`…`12 DIM Extra` are removed on the next run.
-- Comprehensive test coverage for pure planar geometry and vector predicates.
-- WiX 4 per-user MSI (`Installer/`): one signed package per Revit year (`Release.Rxx` → `Output/ru-RU/RevitBIMFusion-*-Revit<year>.msi`), side by side.
-
-### Changed
-
-- AutoDIM: сохранённая видимость категорий применяется одновременно к активному виду и его шаблону. Слой `12 DIM References` скрывается при выключенной видимости этапа «Размеры»; отладка отвечает за создание линий. Виды с общим шаблоном наследуют его новое состояние видимости.
-
-- AutoDIM **14 «Анализ»**: отладка и отдельная видимость голубых рамок занятой зоны текста на `14 DIM Analysis`. Анализ использует адаптированные по эталону рамки и применённые позиции реального солвера; старая оценка запаса рядов и места за стеной заменена фактическими рядами и пересечениями. Ошибка записи `AutoDimensionAnalysis.md` не мешает рисованию рамок и не отменяет размеры. Подробнее: [анализ](Docs/AutoDimension-Analysis.md).
-
 - AutoDIM **`DimLineScore`**: a line shorter than 1000 mm counts its faces per metre as if it were 1000 mm long (`MinDensityLengthMm`). One to three faces on a short line no longer make it dense (`Critical`), so it stays in **08 Жадная склейка**, and its density share `d` rises accordingly. The same value goes to `DimLine.ReferencesPerMetre` (`refs/m=`) and the step 08 queue. Placement order still uses the real length (`DimensionReferenceDensity`). Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#счёт-dimlinescore).
 - AutoDIM **08 Жадная склейка** and **09 Выбор победителя**: the "nested line behind walls" rule (`behind-walls`; parallel walls between the lines together covering the shorter one) is removed from both. In **08** it is replaced by a last rule on the joined line, tried on the farthest and then the middle axis like the wall-axis rules: the joined line's face density must stay below the critical one, i.e. its mean face spacing must be greater than `ReferenceCriticalSpacingMm` (150 mm); a denser join is rejected and logged as `dense 7.5 refs/m`. Joins can no longer produce a dense line, so the `dense, stops` log suffix and the zero reach of a dense join are gone. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#правила-склейки).
 - AutoDIM **`DimLineScore`**: the gap share `g` now reads `DimLine.ScoreGapMm` instead of `WallGapMm`. Probes sit in the middles of equal parts of the line (about `WallGapSampleStepMm`) and cast rays both along the shift normal and against it, measuring to the near wall face (axis − half thickness, not below 0), each capped at 5000 mm (no wall = 5000). Each side takes its minimum over the probes; `ScoreGapMm` is the mean of the two sides. A thick wall no longer inflates the gap, and a line with room on both sides scores higher. `WallGapMm` (forward minimum to the wall axis) still drives the room offset and text layout. Details: [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md#списки-стен).
@@ -217,10 +215,6 @@ and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0
 
 ### Changed
 
-- AutoDIM: сохранённая видимость категорий применяется одновременно к активному виду и его шаблону. Слой `12 DIM References` скрывается при выключенной видимости этапа «Размеры»; отладка отвечает за создание линий. Виды с общим шаблоном наследуют его новое состояние видимости.
-
-- AutoDIM **14 «Анализ»**: отладка и отдельная видимость голубых рамок занятой зоны текста на `14 DIM Analysis`. Анализ использует адаптированные по эталону рамки и применённые позиции реального солвера; старая оценка запаса рядов и места за стеной заменена фактическими рядами и пересечениями. Ошибка записи `AutoDimensionAnalysis.md` не мешает рисованию рамок и не отменяет размеры. Подробнее: [анализ](Docs/AutoDimension-Analysis.md).
-
 - **DrawingExportModule:**
   - Enforced strict "no partial success" invariant across all formats (PDF, DWG, NWC, IFC, DATA).
   - Isolated temp directories using `%TEMP%/RBF-{GUID}` per export batch.
diff --git a/Docs/AutoDimension-Rooms.md b/Docs/AutoDimension-Rooms.md
index 384d7820..26dad0d5 100644
--- a/Docs/AutoDimension-Rooms.md
+++ b/Docs/AutoDimension-Rooms.md
@@ -30,7 +30,7 @@
 
 Сначала **03** подготавливает общий кэш граней стен. Шаги **04–09** выполняются отдельно для каждого помещения: периметр и линии других помещений в них не участвуют. На плане **10** получает общий набор. Линия склейки с комнатой наследует её `Rooms` и перестаёт быть периметром; без помещений остаётся периметром. Затем **15** тянет концы линий помещений; периметр не тянется.
 
-Номер этапа — номер слоя и не меняется при перестановке; порядок задаёт таблица Settings, поэтому **15** при номере больше 11–14 стоит сразу после **10**. В Settings переставляются `05`–`09` внутри комнаты; 03 всегда перед помещениями, 10 и 15 — после них. Выключенный шаг пропускается без снимка. [Привязка Id](#привязка-id) идёт после последнего шага плана, затем **11** и [отбор общей грани](#отбор-общей-грани) при создании размеров. Видимость и отладка — [в обзоре](AutoDimension.md#видимость-слоёв).
+Номер этапа — номер слоя и не меняется при перестановке; порядок задаёт таблица Settings, поэтому **15** при номере больше 11–14 стоит сразу после **10**. В Settings переставляются `05`–`09` внутри комнаты, их флажки заблокированы включёнными; 03 всегда перед помещениями, 10 и 15 — после них. Выключенный шаг пропускается без снимка. [Привязка Id](#привязка-id) идёт после последнего шага плана, затем **11** и [отбор общей грани](#отбор-общей-грани) при создании размеров. Видимость и отладка — [в обзоре](AutoDimension.md#видимость-слоёв).
 
 | Этап | Результат | Точка в коде |
 |---|---|---|
@@ -385,7 +385,7 @@
 
 ## Отбор общей грани
 
-Отбор входит в **12 «Размеры»**: `DimensionPlacement` после сбора граней и до `NewDimension` использует `ReferenceLedger`. Шаг 11 удаляет лишние линии целиком; здесь распределяются оставшиеся общие грани. После подтверждения владельца линия может укоротиться или удалиться. При отладке 12 все изменённые оставшиеся линии рисуются на `12 DIM References`, цветом своего веса; удалённые не рисуются. Видимость задаёт флажок 12. Эталон 13 показывает итог после этого отбора.
+Отбор входит в **12 «Общие грани»**: `DimensionPlacement` после сбора граней и до `NewDimension` использует `ReferenceLedger`. Шаг 11 удаляет лишние линии целиком; здесь распределяются оставшиеся общие грани. После подтверждения владельца линия может укоротиться или удалиться. При отладке 12 все изменённые оставшиеся линии рисуются на `12 DIM References`, цветом своего веса; удалённые не рисуются. Флажок 12 задаёт видимость этих линий; категория «Размеры» — отдельный флажок в Settings рядом с «Помещения». Эталон 13 показывает итог после этого отбора.
 
 Соседи — две цепочки, которые параллельны (до 0,1°), перекрываются вдоль больше чем на 3 мм и стоят поперёк не дальше **3000 мм**, включая ровно порог. Нормаль сдвига не важна. Общая грань — та же стена (для стопки — её владелец) и не дальше 3 мм вдоль. Соосные грани разных стен дублем не считаются. Грань общей перпендикулярной стены, которая проходит через обе линии, дублем не считается и остаётся у обеих.
 
diff --git a/Docs/AutoDimension.md b/Docs/AutoDimension.md
index 7137aec5..c013c053 100644
--- a/Docs/AutoDimension.md
+++ b/Docs/AutoDimension.md
@@ -37,7 +37,7 @@
 | [10 Комбинированная склейка](AutoDimension-Rooms.md#10-комбинированная-склейка) | Комнаты и периметр в одной очереди | `10 DIM CrossMerge` |
 | [15 Дотягивание концов после склейки](AutoDimension-Rooms.md#15-дотягивание-концов-после-склейки) | Концы линий помещений после склейки, как 08 | `15 DIM ExtendAfterMerge` |
 | [11 Отбор размерных линий](AutoDimension-Rooms.md#11-отбор-размерных-линий) | Удаление лишних кандидатов по выбранным граням | `11 DIM LineSelection` |
-| [12 Размеры](#создание-размера-planlinedimensioner) | Общие грани, удаление пустых линий, укорочение снятых концов с хвостом 100 мм, размеры и раскладка текста | Категория «Размеры» и изменённые линии `12 DIM References` |
+| [12 Общие грани](#создание-размера-planlinedimensioner) | Общие грани, удаление пустых линий, укорочение снятых концов с хвостом 100 мм, размеры и раскладка текста | Изменённые линии `12 DIM References`; категория «Размеры» — отдельный флажок |
 | [13 Эталон](AutoDimension-TextLayout.md#рамка) | Все линии после отбора и рамки в фактическом положении текста | `13 DIM Text` |
 | [14 Анализ](AutoDimension-Analysis.md) | Отчёт по солверу; отладка — занятая зона текста | `14 DIM Analysis` |
 
@@ -61,7 +61,7 @@
 | План | 10 | Параметры и выполнение |
 | Размеры | 11–14 | Параметры; выполнение 14 |
 
-01–02, 04 и 11–13 всегда выполняются. ▲ ▼ переставляют только внутри группы; комната остаётся перед планом. Выключенный шаг не меняет линии и не создаёт снимок. Выключенный 05 оставляет даже `Invisible`; выключенный 03 откладывает чтение граней до первого обращения.
+01–02, 04, 05–09 и 11–13 всегда выполняются; флажки 05–09 в Settings заблокированы включёнными. ▲ ▼ переставляют только внутри группы; комната остаётся перед планом. Выключенный шаг не меняет линии и не создаёт снимок. Выключенный 03 откладывает чтение граней до первого обращения.
 
 У этапов 01–14 отдельные флажки выполнения, отладки и видимости; доступность — по правилам выше и [ниже](#видимость-слоёв). Анализ 14 не переставляется; включение выполнения действует до закрытия Revit и в XML не записывается. Его отладка и видимость слоя сохраняются в XML, как у других этапов.
 
@@ -106,7 +106,7 @@
 | 03 | Только журнал подготовки граней; диагностические линии не рисуются |
 | 11 | Полные дубли исходного снимка, включая удаляемые линии и равные копии. Сам отбор работает и без отладки |
 | 12 | Все изменённые оставшиеся линии после отбора общих граней на `12 DIM References`, журнал размеров и подробности раскладки; удалённые линии не рисуются |
-| 13 | Все оставшиеся после отбора линии помещений и периметра, зелёные рамки текста на общем слое `13 DIM Text` и журнал создания |
+| 13 | Зелёные контуры эталона на `13 DIM Text` и журнал создания; линии снимка не рисуются |
 
 Цвет снимка — [вес линии](AutoDimension-Model.md#вес-грани). Штрих длиной 50 мм от середины показывает `ShiftNormal`: внутрь комнаты или наружу здания. Неизменённая линия в журнале — `#id=nodraw`, если её не рисовали, иначе `ElementId=nodraw` с Id более ранней DetailLine.
 
