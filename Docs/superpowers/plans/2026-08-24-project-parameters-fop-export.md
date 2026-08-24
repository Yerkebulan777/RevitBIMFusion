# Экспорт ФОП параметров проекта Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Добавить ribbon-команду для выгрузки общих параметров активного проекта в применимый ФОП Revit.

**Architecture:** Revit API-слой собирает определения в чистую модель; сериализатор создаёт табличный ФОП. Handler сохраняет временный файл, проверяет его собственным парсером Revit и только затем заменяет выбранный файл.

**Tech Stack:** C# latest, Autodesk Revit API 2019/2023/2026, xUnit.

## Global Constraints

- Поддерживаются `Debug.R19`, `Debug.R23` и `Debug.R26`.
- ФОП содержит `META 2 1`, `GROUP`, `PARAM`; поля разделяет табуляция; кодировка — Unicode UTF-16 LE с BOM; `PARAM` включает `HIDEWHENNOVALUE`.
- Сохраняются GUID и исходные `ExternalDefinition.OwnerGroup`; привязки и режим экземпляр/тип не входят в ФОП.
- В Revit 2019 `FAMILYTYPE` экспортируется лишь при нахождении его `DATACATEGORY` в подключённом исходном ФОП по GUID; иначе экспорт отменяется до записи.
- Комментарии и XML-документация пишутся на русском, логи используют структурированные шаблоны.

---

### Task 1: Чистый сериализатор ФОП

**Files:**

- Create: `ProjectParametersExportModule/Models/SharedParameterDefinition.cs`
- Create: `ProjectParametersExportModule/Services/FopSerializer.cs`
- Create: `AutoDimensionModule.Tests/FopSerializerTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`

**Interfaces:**

- Produces: `SharedParameterDefinition(Guid Guid, string Name, string DataType, string DataCategory, string GroupName, bool Visible, string Description, bool UserModifiable)`.
- Produces: `FopSerializer.Serialize(IReadOnlyCollection<SharedParameterDefinition>) : string`.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void Serialize_WritesRevitFopBlocks()
{
    var definitions = new[]
    {
        new SharedParameterDefinition(Guid.Parse("5dd0664d-7671-4885-a1db-98d29bf7e1df"), "Марка", "TEXT", "", "АР", true, "Идентификатор", true),
        new SharedParameterDefinition(Guid.Parse("0cc01196-d93b-4b2e-b0d0-1274773f1143"), "Длина", "LENGTH", "", "ОВ", false, "", false),
    };

    string result = FopSerializer.Serialize(definitions);

    Assert.Contains("*META\tVERSION\tMINVERSION", result);
    Assert.Contains("GROUP\t1\tАР", result);
    Assert.Contains("PARAM\t5dd0664d-7671-4885-a1db-98d29bf7e1df\tМарка\tTEXT\t\t1\t1\tИдентификатор\t1", result);
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~FopSerializerTests`

Expected: FAIL because the linked model and serializer do not yet exist.

- [ ] **Step 3: Implement the minimal model and serializer**

```csharp
public sealed record SharedParameterDefinition(Guid Guid, string Name, string DataType, string DataCategory, string GroupName, bool Visible, string Description, bool UserModifiable);

public static string Serialize(IReadOnlyCollection<SharedParameterDefinition> definitions)
{
    // Заголовки META/GROUP/PARAM, стабильные идентификаторы групп,
    // сортировка по группе, имени и GUID; Escape заменяет CR, LF и TAB на пробел.
}
```

- [ ] **Step 4: Cover escaping and run the test class**

```csharp
[Theory]
[InlineData("A\tB", "A B")]
[InlineData("A\r\nB", "A B")]
public void Serialize_ReplacesFieldDelimiters(string source, string expected)
{
    string result = FopSerializer.Serialize([new(Guid.Empty, source, "TEXT", "", "Group", true, source, true)]);
    Assert.DoesNotContain(source, result);
    Assert.Contains(expected, result);
}
```

Run: `dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~FopSerializerTests`

Expected: PASS.

- [ ] **Step 5: Commit**

Run: `git add ProjectParametersExportModule AutoDimensionModule.Tests; git commit -m "feat: add FOP serializer"`

### Task 2: Revit API-экспорт и проверка формата

**Files:**

- Create: `ProjectParametersExportModule/ProjectParametersExportModule.csproj`
- Create: `ProjectParametersExportModule/Services/ProjectParameterFopExporter.cs`
- Create: `ProjectParametersExportModule/Services/FopFileValidator.cs`
- Create: `ProjectParametersExportModule/Services/FamilyTypeDataCategoryReader.cs`

**Interfaces:**

- Produces: `ProjectParameterExportResult(int ExportedCount, string FilePath)`.
- Produces: `ProjectParameterFopExporter.Export(Document document, Application application, string filePath)`.

- [ ] **Step 1: Extract external definitions**

```csharp
DefinitionBindingMapIterator iterator = document.ParameterBindings.ForwardIterator();
iterator.Reset();
while (iterator.MoveNext())
{
    if (iterator.Key is ExternalDefinition definition)
        definitions.Add(CreateDefinition(definition, sourceDataCategories));
}
```

Copy the GUID, `OwnerGroup.Name`, `Visible`, `Description` and `UserModifiable`. On `REVIT2019`, map every non-family `ParameterType` to the standard FOP token and recover `FAMILYTYPE` data categories from the currently connected FOP. On 2023+, detect category type IDs with `Category.IsBuiltInCategory`, output `FAMILYTYPE` and the numeric `Category.GetBuiltInCategory`; map ordinary values via `UnitUtils.GetTypeCatalogStringForSpec` plus explicit `SpecTypeId` tokens `TEXT`, `INTEGER`, `YESNO`, `URL`, `MULTILINETEXT`, `MATERIAL`, `IMAGE`, `LOADCLASSIFICATION`, `NUMBEROFPOLES`.

- [ ] **Step 2: Write to a sibling temporary file and validate it with Revit**

```csharp
string originalPath = application.SharedParametersFilename;
try
{
    application.SharedParametersFilename = temporaryPath;
    if (application.OpenSharedParameterFile() is null)
        throw new InvalidOperationException("Revit не распознал сформированный ФОП.");
}
finally
{
    application.SharedParametersFilename = originalPath;
}
```

Use `File.WriteAllText(temporaryPath, fop, Encoding.Unicode)`; replace the destination only after the validator succeeds; delete the temporary file in `finally`.

- [ ] **Step 3: Build each API target**

Run: `dotnet build ProjectParametersExportModule/ProjectParametersExportModule.csproj -c Debug.R19; dotnet build ProjectParametersExportModule/ProjectParametersExportModule.csproj -c Debug.R23; dotnet build ProjectParametersExportModule/ProjectParametersExportModule.csproj -c Debug.R26`

Expected: PASS for all targets.

- [ ] **Step 4: Commit**

Run: `git add ProjectParametersExportModule; git commit -m "feat: export project parameters as Revit FOP"`

### Task 3: Ribbon integration

**Files:**

- Create: `RevitBIMFusion/Commands/ProjectParametersExportHandler.cs`
- Create: `RevitBIMFusion/Commands/Dispatched/ExportProjectParametersCommand.cs`
- Modify: `RevitBIMFusion/Infrastructure/AppServices.cs`
- Modify: `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs`
- Modify: `RevitBIMFusion/RevitBIMFusion.csproj`

**Interfaces:**

- Consumes: `ProjectParameterFopExporter.Export`.
- Produces: `ExportProjectParametersCommand : RevitApplicationCommand<ProjectParametersExportHandler>`.

- [ ] **Step 1: Implement the handler and dispatched command**

```csharp
using var dialog = new SaveFileDialog { Filter = "Revit shared parameter files (*.txt)|*.txt", FileName = "Project_Shared_Parameters.txt", Title = "Экспорт общих параметров проекта" };
if (dialog.ShowDialog() != DialogResult.OK) return Result.Cancelled;
ProjectParameterExportResult result = exporter.Export(uidoc.Document, commandData.Application.Application, dialog.FileName);
TaskDialog.Show("Экспорт ФОП", $"Экспорт завершён. Параметров: {result.ExportedCount}\nФайл: {result.FilePath}");
```

Create `ExportProjectParametersCommand` with manual transaction and regeneration attributes. Initialise log `FOP`; log count and path through named placeholders.

- [ ] **Step 2: Register the handler, reference the module and add the button**

```csharp
_ = panel.AddPushButton<ExportProjectParametersCommand>("Export Project Parameters")
    .SetToolTip("Экспортирует общие параметры текущего проекта в ФОП Revit.");
```

Add the `ProjectReference` and the `AppServices.ResolveHandlerType` branch that creates `ProjectParametersExportHandler`.

- [ ] **Step 3: Test and build the deployed host**

Run: `dotnet test AutoDimensionModule.Tests --filter FullyQualifiedName~FopSerializerTests; dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R23`

Expected: PASS and successful deployment for Revit 2023.

- [ ] **Step 4: Commit**

Run: `git add RevitBIMFusion; git commit -m "feat: add project parameter export ribbon command"`

### Task 4: Documentation and acceptance verification

**Files:**

- Modify: `Docs/Architecture.md`
- Modify: `Docs/superpowers/specs/2026-08-24-project-parameters-fop-export-design.md`

- [ ] **Step 1: Document the command, built-in Revit validation and 2019 Family Type limitation**

- [ ] **Step 2: Run the complete static verification matrix**

Run: `dotnet test AutoDimensionModule.Tests; dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R19; dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R23; dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R26; git diff --check`

Expected: PASS.

- [ ] **Step 3: In Revit 2023 browse the exported file in Manage → Shared Parameters, then bind one definition in another project; confirm its original group, GUID, name and data type.**

- [ ] **Step 4: Run `detect_changes({ scope: "all", repo: "RevitBIMFusion" })`, review scope, and commit the remaining docs and integration changes.**

## Self-review

- Tasks 1–2 cover valid syntax, original GUID/group retention, family-type safety and Revit parser validation.
- Task 3 covers the required module/button pattern.
- Task 4 covers all target builds and the requested other-project acceptance check.
