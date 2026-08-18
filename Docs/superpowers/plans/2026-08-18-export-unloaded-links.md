# Удаление выгруженных связей перед экспортом — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Удалять перед экспортом все выгруженные Revit-связи, включая `Attachment`.

**Architecture:** Чистая политика определяет, требует ли связь удаления по её состоянию загрузки. `LinkHelper` применяет эту политику в уже существующей транзакции и удаляет связь через `TryDeleteLink`; поведение `STR` и дедупликация не меняются.

**Tech Stack:** C#, Revit API, xUnit, .NET 8.

## Global Constraints

- Поддерживаемые целевые платформы: `net47`, `net48`, `net8.0-windows7.0`.
- Все изменения Revit-документа остаются внутри существующей транзакции `CheckLinks`.
- Не загружать выгруженные связи перед удалением.
- Не менять ветку `STR`, дедупликацию и обработку невалидных внешних ссылок.

---

### Task 1: Политика удаления выгруженной связи

**Files:**
- Create: `RevitUtils/Helpers/LinkCleanupPolicy.cs`
- Modify: `RevitUtils/Helpers/LinkHelper.cs:178-191`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`
- Create: `AutoDimensionModule.Tests/LinkCleanupPolicyTests.cs`

**Interfaces:**
- Consumes: `bool isLoaded` из `RevitLinkType.IsLoaded`.
- Produces: `LinkCleanupPolicy.ShouldDelete(bool isLoaded)`, возвращающий `true` только для выгруженной связи.

- [ ] **Step 1: Write the failing test**

```csharp
[Theory]
[InlineData(false, true)]
[InlineData(true, false)]
public void ShouldDeleteReturnsTrueOnlyForUnloadedLinks(bool isLoaded, bool expected)
{
    Assert.Equal(expected, LinkCleanupPolicy.ShouldDelete(isLoaded));
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter FullyQualifiedName~LinkCleanupPolicyTests`

Expected: build failure because `LinkCleanupPolicy` is not defined.

- [ ] **Step 3: Write minimal implementation**

```csharp
internal static class LinkCleanupPolicy
{
    internal static bool ShouldDelete(bool isLoaded) => !isLoaded;
}
```

Use it in `HandleUnloadedLink`:

```csharp
if (!LinkCleanupPolicy.ShouldDelete(RevitLinkType.IsLoaded(doc, linkType.Id)))
{
    return;
}

_ = TryDeleteLink(doc, linkType.Id, SafeLinkName(linkType), logger);
```

- [ ] **Step 4: Run test and build to verify it passes**

Run: `dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter FullyQualifiedName~LinkCleanupPolicyTests` and `dotnet build RevitUtils/RevitUtils.csproj -p:Configuration=Debug.R26`.

Expected: test passes; RevitUtils builds without errors.

- [ ] **Step 5: Review changed symbols and commit**

Run: `node .gitnexus/run.cjs detect-changes --repo RevitBIMFusion --scope all`.

Expected: only `LinkHelper.HandleUnloadedLink` and the new policy are affected; export preflight paths are the expected impact.
