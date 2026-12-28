# Adaptive review window Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** the clash review window stays usable when resized or snapped.

**Architecture:** one XAML tree; a `SizeChanged` handler moves the side panel under the table through `Grid` attached properties.

**Tech Stack:** WPF, net47–net8 (no `Math.Clamp`).

**Spec:** Docs/superpowers/specs/2026-12-28-adaptive-review-window-design.md

## Global Constraints

- Wide layout unchanged; minimum window 480×520.

## Review Focus

- Short and narrow window with the auto-fix panel open: the table must not vanish unnoticed.
- Several linked files in the stacked panel: the preview must stay visible.
- Snap, maximize, restore: the layout follows each time.

---

### Task 1: Stacked layout

**Files:** Modify `ClashWorksModule/Ui/ClashReviewWindow.xaml`, `ClashReviewWindow.xaml.cs`

**Interfaces:** `OnWindowSizeChanged` stacks below a width of 720.

- [x] Name the side column, panel, preview and actions; add a row for the stacked panel; lower the minimum size.
- [x] Add `OnWindowSizeChanged`.
- [x] Build: `dotnet build ClashWorksModule -c Debug.R23 -warnaserror` — 0 warnings.
- [x] Render the stacked XAML outside Revit and look at it.
- [x] Write the width rule; rebuild, `dotnet test ClashWorksModule.Tests`, `detect_changes`, commit, push.
