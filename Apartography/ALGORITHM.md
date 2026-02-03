# Apartography Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- Resolve active document and build analysis context.
- Initialization stage: load room mappings, collect levels, detect stair points.
- For each level with an active phase: collect rooms and doors, build room graph.
- Detect corridors, group and classify rooms, and assign apartment numbers.
- Result stage: flatten residential groups into final room list and log counts.

## Core Components

### Analyzers
- **RoomAnalyzer** - Main analyzer that processes rooms using pipeline stages
- **Pipeline** - Chain of analysis stages that process room data

### Services
- **RoomAnalyzer** - Extracts room data from Revit document
- **DoorAnalyzer** - Processes door information
- **WallAnalyzer** - Analyzes wall data
- **BoundaryAnalyzer** - Detects room boundaries
- **RoomGraphBuilder** - Builds graph representation of room relationships
- **RoomGroupingService** - Groups rooms into apartments
- **AreaCalculator** - Calculates room and apartment areas
- **CorridorDetector** - Detects and analyzes corridors
- **CorridorWeightCalculator** - Calculates corridor weights for grouping
- **GroupClassifier** - Classifies room groups
- **NumberingService** - Assigns apartment numbers
- **SpatialIndex** - Spatial indexing for efficient room queries
- **RoomMappingManager** - Manages room type mappings from XML
- **RoomMappingServiceWrapper** - Wraps room mapping service

### Data Models
- **RoomInfo** - Core data model for room analysis
- **ApartmentInfo** - Apartment grouping results
- **AnalysisContext** - Context for analysis pipeline

## Pipeline Stages
1. **InitializationStage** - Load room mappings and collect basic data
2. **LevelProcessingStage** - Process each level with active phase
3. **RoomCollectionStage** - Collect rooms and doors
4. **GraphBuildingStage** - Build room graph relationships
5. **CorridorDetectionStage** - Detect and analyze corridors
6. **GroupingStage** - Group rooms into apartments
7. **ClassificationStage** - Classify room groups
8. **ResultStage** - Flatten results and assign apartment numbers
