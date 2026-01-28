# SiteLayout Algorithm

## Command Handler: `SiteLayoutHandler`

### Selection Logic
The command's behavior is determined by the user's selection:
- **1 Mass Instance**: Updates levels and mass floors for an existing mass.
- **3+ Boundary Curves**: Creates a new mass and its associated levels/mass floors.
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
    -   If any parameter is missing, the command fails with an error message.

2.  **Display UI**:
    -   The extracted parameters are loaded into the `SiteLayoutParametersViewModel`.
    -   The UI window is shown in a **locked** state (`ViewModel.IsLocked = true`), preventing user edits.

3.  **Apply and Save**:
    -   If the user clicks "OK":
        -   The command calls `MassCreationService.ApplySiteLayoutToExistingMass`. This method does **not** modify the mass geometry.
        -   It proceeds to the **Level and Mass Floor Creation** workflow (see below).
        -   The extracted parameters are saved to user settings for the next run.
    -   If the user clicks "Cancel", the operation is cancelled.

---

### Workflow 2: Boundary Curves Selected

1.  **Load Parameters**:
    -   The application loads the most recently saved `SiteLayoutParameters` from user settings.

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
        -   After the mass is created, the service proceeds to the **Level and Mass Floor Creation** workflow (see below).
        -   The user-confirmed parameters are saved to settings.
    -   If the user clicks "Cancel", the operation is cancelled.

---

### Core Logic: Level and Mass Floor Creation

This is the central logic performed by `MassCreationService` for both new and existing masses.

1.  **Delete Existing Levels (Optional)**:
    -   Checks the `SiteLayoutParameters.DeleteExistingLevels` boolean property.
    -   If `true`, it deletes all project levels **except** for the base level (elevation ≈ 0) and the level the mass instance is placed on.

2.  **Create or Get Levels**:
    -   The service calculates the required elevations for all new levels based on the parameters: first floor, typical floors, and parapet.
    -   For each required elevation, it checks if a level already exists (within a small tolerance).
    -   If a level does not exist, a new `Level` is created.
    -   The service ensures all created levels have unique names, typically by appending an index (e.g., `"Уровень 1"`, `"Уровень 2"`).

3.  **Create Mass Floors**:
    -   After ensuring all necessary levels exist, the service iterates through them.
    -   For each level, it adds a "Mass Floor" to the mass instance. This makes the mass geometry sliceable at each level, allowing for calculations like floor area.

---

### Common Steps (Both Workflows)

-   **Global Parameter**: Ensures a global parameter named `"Площадь земельного участка"` (Land Area) exists in the project.
-   **Base Level**: Finds a project level with an elevation of approximately `0.0` to serve as a reference.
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
    -   `DeleteExistingLevels` (New)
-   **`SiteLayoutParametersViewModel`**: The view model for the UI, which exposes properties for data binding and commands for user interaction.