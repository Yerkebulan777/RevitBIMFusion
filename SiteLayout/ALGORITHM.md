# SiteLayout Algorithm

## Command Flow

### Selection Validation
- **1 mass instance** → apply parameters to existing mass
- **3+ boundary curves** → create new mass by boundaries
- **Otherwise** → cancel with user message

### Workflow Branch 1: Existing Mass (Mass Instance Selected)

1. **Extract parameters from mass family**
   - Access type parameters via `FamilyInstance.Symbol` (FamilySymbol)
   - Extract type parameters:
     - "Высота 1 этаж" → `FirstFloorHeightMm` (convert feet to mm)
     - "Высота парапета" → `ParapetHeightMm` (convert feet to mm)
     - "Высота типовой этаж" → `TypicalFloorHeightMm` (convert feet to mm)
     - "Этажность" → `TypicalFloorsCount` (integer)
   - If any parameter is missing → return error message

2. **Display parameters window with locked controls**
   - Load extracted parameters into ViewModel
   - Set `ViewModel.IsLocked = true`
   - Show window (all input controls disabled via `IsEnabled="{Binding IsEditable}"`)
   - User can only review parameters, not edit them

3. **Apply and save**
   - If user clicks OK:
     - Apply extracted parameters to existing mass
     - Save parameters to settings
     - Log success
   - If user clicks Cancel:
     - Return `Result.Cancelled`

### Workflow Branch 2: Boundary Curves (3+ Curves Selected)

1. **Load saved parameters**
   - Load last saved parameters from settings
   - Set `ViewModel.IsLocked = false`

2. **Display parameters window with editable controls**
   - Show window (all input controls enabled)
   - User can modify all parameters

3. **Create mass and save**
   - If user clicks OK:
     - Create new mass from curves with user-defined parameters
     - Save parameters to settings
     - Log success
   - If user clicks Cancel:
     - Return `Result.Cancelled`

### Common Steps (Both Branches)

- **Ensure global parameter**: Create/verify "Площадь земельного участка" (Land Area) global parameter exists
- **Get base level**: Find level with elevation ≈ 0.000
- **Post command**: Execute "Show Mass" Revit command at the end
- **Failure handling**: Suppress/restore failures with try-finally block

## Key Implementation Details

### Parameter Extraction Method
```csharp
private static SiteLayoutParameters? ExtractParametersFromMass(FamilyInstance massInstance)
```
- Returns `null` if required parameters are not found
- Converts Revit internal units (feet) to millimeters using `UnitManager.FootToMm()`

### UI Locking Mechanism
- **ViewModel properties**:
  - `IsLocked` (bool): Controls whether parameters are locked
  - `IsEditable` (bool): Computed property = `!IsLocked`
- **XAML bindings**: All input controls bind `IsEnabled` to `IsEditable`

### Parameter Names (Russian)
- Must match exactly as defined in family type:
  - "Высота 1 этаж"
  - "Высота парапета"
  - "Высота типовой этаж"
  - "Этажность"

## Services Used

- **MassCreationService**: Creates mass from curves or applies layout to existing mass
- **SettingsService**: Saves/loads parameters to/from JSON in AppData
- **UnitManager**: Converts between Revit internal units (feet) and millimeters

## Error Handling

- Missing required parameters → `Result.Failed` with error message
- User cancellation → `Result.Cancelled` with cancellation message
- Null validation for Document, UIApplication, ActiveView
- Failure suppression during execution with guaranteed restoration
