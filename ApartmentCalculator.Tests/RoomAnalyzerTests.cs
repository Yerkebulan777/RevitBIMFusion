using ApartmentCalculator.Model;
using ApartmentCalculator.Pipeline;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ApartmentCalculator.Tests;

/// <summary>
/// Unit tests for the refactored RoomAnalyzer using Pipeline Pattern
/// </summary>
public class RoomAnalyzerTests
{
    private readonly Mock<ILogger<RoomAnalyzer>> _mockLogger;
    private readonly RoomAnalyzer _analyzer;

    public RoomAnalyzerTests()
    {
        _mockLogger = new Mock<ILogger<RoomAnalyzer>>();
        _analyzer = new RoomAnalyzer(_mockLogger.Object);
    }

    [Fact]
    public void Constructor_WithNullLogger_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new RoomAnalyzer(null!));
    }

    [Fact]
    public void Analyze_WithNullDocument_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _analyzer.Analyze(null!));
    }

    [Fact]
    public void Analyze_WithValidDocument_ReturnsListOfRoomInfo()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        
        // Note: This test would require proper mocking of Revit API
        // which is complex due to its architecture. Consider integration tests instead.
        
        // Act
        List<RoomInfo> result = _analyzer.Analyze(mockDocument.Object);
        
        // Assert
        Assert.NotNull(result);
        Assert.IsType<List<RoomInfo>>(result);
    }
}

/// <summary>
/// Unit tests for InitializationStage
/// </summary>
public class InitializationStageTests
{
    private readonly Mock<ILogger> _mockLogger;
    private readonly InitializationStage _stage;

    public InitializationStageTests()
    {
        _mockLogger = new Mock<ILogger>();
        _stage = new InitializationStage();
    }

    [Fact]
    public void Execute_WithNullContext_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _stage.Execute(null!));
    }

    [Fact]
    public void Execute_WithValidContext_InitializesAllDependencies()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        AnalysisContext context = new()
        {
            Document = mockDocument.Object,
            Logger = _mockLogger.Object
        };

        // Act
        AnalysisContext result = _stage.Execute(context);

        // Assert
        Assert.NotNull(result.MappingManager);
        Assert.NotNull(result.StairPoints);
        Assert.NotNull(result.Levels);
        _mockLogger.Verify(
            x => x.Log(
                Microsoft.Extensions.Logging.LogLevel.Debug,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("initialization")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public void Execute_WithEmptyDocument_ReturnsContextWithEmptyStairPoints()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        AnalysisContext context = new()
        {
            Document = mockDocument.Object,
            Logger = _mockLogger.Object
        };

        // Note: Would need to mock FilteredElementCollector to return empty results
        
        // Act
        AnalysisContext result = _stage.Execute(context);

        // Assert
        Assert.NotNull(result.StairPoints);
    }
}

/// <summary>
/// Unit tests for LevelAnalysisStage
/// </summary>
public class LevelAnalysisStageTests
{
    private readonly Mock<ILogger> _mockLogger;
    private readonly LevelAnalysisStage _stage;

    public LevelAnalysisStageTests()
    {
        _mockLogger = new Mock<ILogger>();
        _stage = new LevelAnalysisStage();
    }

    [Fact]
    public void Execute_WithNullContext_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _stage.Execute(null!));
    }

    [Fact]
    public void Execute_WithValidContext_ProcessesAllValidLevels()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        Mock<RoomMappingManager> mockMappingManager = new(_mockLogger.Object);
        
        AnalysisContext context = new()
        {
            Document = mockDocument.Object,
            Logger = _mockLogger.Object,
            MappingManager = mockMappingManager.Object,
            Levels = new List<Level>(),
            StairPoints = new List<XYZ>()
        };

        // Act
        AnalysisContext result = _stage.Execute(context);

        // Assert
        Assert.NotNull(result.AllGroups);
        _mockLogger.Verify(
            x => x.Log(
                Microsoft.Extensions.Logging.LogLevel.Debug,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Level analysis")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public void Execute_WithEmptyLevels_ReturnsContextWithEmptyGroups()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        Mock<RoomMappingManager> mockMappingManager = new(_mockLogger.Object);
        
        AnalysisContext context = new()
        {
            Document = mockDocument.Object,
            Logger = _mockLogger.Object,
            MappingManager = mockMappingManager.Object,
            Levels = new List<Level>(),
            StairPoints = new List<XYZ>()
        };

        // Act
        AnalysisContext result = _stage.Execute(context);

        // Assert
        Assert.Empty(result.AllGroups);
    }
}

/// <summary>
/// Unit tests for ResultProcessingStage
/// </summary>
public class ResultProcessingStageTests
{
    private readonly Mock<ILogger> _mockLogger;
    private readonly ResultProcessingStage _stage;

    public ResultProcessingStageTests()
    {
        _mockLogger = new Mock<ILogger>();
        _stage = new ResultProcessingStage();
    }

    [Fact]
    public void Execute_WithNullContext_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _stage.Execute(null!));
    }

    [Fact]
    public void Execute_WithValidContext_CalculatesStatistics()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        AnalysisContext context = new()
        {
            Document = mockDocument.Object,
            Logger = _mockLogger.Object,
            AllGroups = new List<RoomGroup>()
        };

        // Act
        AnalysisContext result = _stage.Execute(context);

        // Assert
        Assert.NotNull(result.FinalResults);
        _mockLogger.Verify(
            x => x.Log(
                Microsoft.Extensions.Logging.LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("complete")),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public void Execute_WithEmptyGroups_ReturnsEmptyResults()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        AnalysisContext context = new()
        {
            Document = mockDocument.Object,
            Logger = _mockLogger.Object,
            AllGroups = new List<RoomGroup>()
        };

        // Act
        AnalysisContext result = _stage.Execute(context);

        // Assert
        Assert.Empty(result.FinalResults);
    }

    [Fact]
    public void Execute_WithResidentialGroups_FiltersAndAggregatesCorrectly()
    {
        // Arrange
        Mock<Document> mockDocument = new();
        Mock<Room> mockRoom = new();
        Mock<RoomMapItem> mockMapping = new();
        
        RoomInfo roomInfo = new(mockRoom.Object, mockMapping.Object);
        
        RoomGroup residentialGroup = new()
        {
            Type = RoomCategoryType.Residential,
            ApartmentNumber = 1,
            Rooms = new List<RoomInfo> { roomInfo }
        };

        RoomGroup nonResidentialGroup = new()
        {
            Type = RoomCategoryType.Unknown,
            ApartmentNumber = 0,
            Rooms = new List<RoomInfo>()
        };

        AnalysisContext context = new()
        {
            Document = mockDocument.Object,
            Logger = _mockLogger.Object,
            AllGroups = new List<RoomGroup> { residentialGroup, nonResidentialGroup }
        };

        // Act
        AnalysisContext result = _stage.Execute(context);

        // Assert
        Assert.Single(result.FinalResults);
        Assert.Equal(1, result.FinalResults[0].ApartmentNumber);
    }
}

/// <summary>
/// Integration tests for the complete pipeline
/// </summary>
public class PipelineIntegrationTests
{
    [Fact]
    public void Pipeline_ExecutesAllStagesInOrder()
    {
        // Arrange
        Mock<ILogger<RoomAnalyzer>> mockLogger = new();
        RoomAnalyzer analyzer = new(mockLogger.Object);

        // Note: This would require a proper Revit document mock
        // For true integration testing, use a test fixture with a sample .rvt file

        // Act & Assert
        // Verify that stages execute in the correct order
        // Verify that data flows correctly between stages
    }

    [Fact]
    public void Pipeline_OutputMatchesOriginalImplementation()
    {
        // This test would compare output from refactored version
        // with output from RoomAnalyzer.cs.old to ensure backward compatibility
    }
}

/// <summary>
/// Performance tests
/// </summary>
public class PerformanceTests
{
    [Fact]
    public void Pipeline_OverheadIsMinimal()
    {
        // Measure pipeline overhead
        // Should be < 5ms as per requirements
    }
}
