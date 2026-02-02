# SiteLayout Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command Handler: `SiteLayoutHandler`

### Selection Logic
The command's behavior is determined by the user's selection:
- **1 Mass Instance**: Updates levels and mass floors for an existing mass.
- **4+ Boundary Curves**: Creates a new mass and its associated levels/mass floors.
- **Otherwise**: Cancels the command with a user-facing message.

---

### Workflow 1: Existing Mass Selected

1.  **Extract Parameters**:
    -   The application accesses the `FamilySymbol` of the selected `FamilyInstance`.
    -   It extracts the following type parameters, converting units from feet to millimeters:
        -   `"Высота 1 этаж"` → `FirstFloorHeightMm`
        -   `"Высота парапета"` → `ParapetHeightMm`
        -   `"Высота типовой этаж"` → `TypicalFloorHeightMm`
        -   `"Этажность"` → `TotalFloorsCount`
        -   `"Общая площадь здания"` → `TotalBuildingArea`
    -   It also requires `"Площадь участка"` to be present for later binding.
    -   If any parameter is missing, the command fails with an error message.

2.  **Display UI**:
    -   The extracted parameters are loaded into the `SiteLayoutParametersViewModel`.
    -   The UI window is shown in a **locked** state (`ViewModel.IsLocked = true`), preventing user edits.

3.  **Compute Area (Optional)**:
    -   The command calculates the maximum horizontal face area from the mass geometry.
    -   If the computed area is greater than `0`, it overrides `TotalBuildingArea`.

4.  **Apply and Save**:
    -   If the user clicks "OK":
        -   The command calls `MassCreationService.ApplySiteLayoutToExistingMass`. This method does **not** modify the mass geometry.
        -   It proceeds to the **Level and Mass Floor Creation** workflow (see below).
        -   It binds the global parameter `"Площадь земельного участка"` to the family type parameter `"Площадь участка"`.
        -   The extracted parameters are saved to user settings for the next run.
    -   If the user clicks "Cancel", the operation is cancelled.

---

### Workflow 2: Boundary Curves Selected

1.  **Load Parameters**:
    -   The application loads the most recently saved `SiteLayoutParameters` from user settings.
    -   It computes the polygon area of the selected curves and assigns it to `TotalBuildingArea`.

2.  **Display UI**:
    -   The loaded parameters are passed to the `SiteLayoutParametersViewModel`.
    -   The UI window is shown in an **editable** state (`ViewModel.IsLocked = false`), allowing the user to make changes.

3.  **Create Mass and Save**:
    -   If the user clicks "OK":
        -   The command calls `MassCreationService.CreateMass`.
        -   This service executes a multi-step process:
            1.  Finds a mass family template (`.rft`) in the Revit application's template directories using the keyword `"формообразующий элемент"`.
            2.  Creates a new, temporary mass family in memory.
            3.  Generates an extrusion form within this family using the selected boundary curves and the total height from the parameters.
            4.  Loads the new family into the project and places an instance at the base level.
            5.  Sets the type parameter `"Общая площадь здания"` based on the boundary curve area.
        -   After the mass is created, the service proceeds to the **Level and Mass Floor Creation** workflow (see below).
        -   It binds the global parameter `"Площадь земельного участка"` to the family type parameter `"Площадь участка"`.
        -   The user-confirmed parameters are saved to settings.
    -   If the user clicks "Cancel", the operation is cancelled.

---

### Core Logic: Level and Mass Floor Creation

This is the central logic performed by `MassCreationService` for both new and existing masses.

1.  **Resolve Base Elevation**:
    -   The service collects sorted levels and searches for a zero level (`≈ 0.0`) or uses the mass instance level.
    -   The base elevation is taken from the zero level, the mass level, or `0.0` if neither is found.
    -   If a zero level exists, it is renamed to the next available `"NN Уровень"` to keep the naming sequence consistent.

2.  **Calculate Target Elevations**:
    -   Derive a list of required elevations from the parameters: first floor, typical floors, and parapet.
    -   All elevations are computed relative to the base elevation.

3.  **Create or Update Levels**:
    -   For each target elevation, the service looks for an existing level within a small tolerance.
    -   If none exists, it creates a new `Level` at that elevation.
    -   If a level already exists, it is reused and renamed to match the naming pattern.

4.  **Apply Naming Pattern**:
    -   Each floor number maps to the base name pattern `"NN Уровень"` (two digits).
    -   If another level already has the same base name, the service adds a dotted suffix that increments (`"NN.1 Уровень"`, `"NN.2 Уровень"`, ...).
    -   This rule applies both to newly created levels and to existing levels at the target elevation.

5.  **Create Mass Floors**:
    -   After ensuring all necessary levels exist, the service iterates through them (including the base level if applicable).
    -   For each level not already associated with the mass, it adds a "Mass Floor" to the mass instance.

---

### Common Steps (Both Workflows)

-   **Global Parameter**: Ensures a global parameter named `"Площадь земельного участка"` (Land Area) exists in the project and binds it to the family type parameter `"Площадь участка"` when a mass is processed.
-   **Base Level**: Resolves a project level with an elevation of approximately `0.0` to serve as a reference for new masses.
-   **Post-Command Action**: Executes Revit's built-in "Show Mass" command (`ID_SHOW_MASS_STANDARD`) to ensure mass elements are visible after the operation completes.
-   **Failure Handling**: Wraps the entire execution in a `try-finally` block to suppress and then restore any Revit failure messages, preventing interruptions.

---

### Services and Models

-   **`MassCreationService`**: Contains the core logic for creating the mass family, placing the instance, managing levels, and creating mass floors.
-   **`SettingsService`**: Handles saving and loading of `SiteLayoutParameters` to a JSON file in the user's `AppData`.
-   **`SiteLayoutParameters` (Model)**: A data object holding all parameters, including:
    -   `FirstFloorHeightMm`
    -   `TypicalFloorHeightMm`
    -   `TotalFloorsCount`
    -   `ParapetHeightMm`
-   **`SiteLayoutParametersViewModel`**: The view model for the UI, which exposes properties for data binding and commands for user interaction.
