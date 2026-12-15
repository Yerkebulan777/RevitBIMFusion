using WorkerBridge.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class TaskFileParserTests
{
    [Fact]
    public void ParseReadsFieldsIgnoringElementNameCase()
    {
        string path = WriteTask("<task><CommandText> PDF </CommandText><FILEPATH>C:/m/a.rvt</FILEPATH><resultFilePath>C:/r/a.xml</resultFilePath></task>");

        try
        {
            TaskFile task = TaskFileParser.Parse(path);

            Assert.Equal("PDF", task.CommandText);
            Assert.Equal("C:/m/a.rvt", task.FilePath);
            Assert.Equal("C:/r/a.xml", task.ResultFilePath);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ParseRejectsMissingFilePath()
    {
        string path = WriteTask("<task><commandText>PDF</commandText><resultFilePath>C:/r/a.xml</resultFilePath></task>");

        try
        {
            _ = Assert.Throws<InvalidDataException>(() => TaskFileParser.Parse(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ParseRejectsRelativeFilePath()
    {
        string path = WriteTask("<task><commandText>PDF</commandText><filePath>m/a.rvt</filePath><resultFilePath>C:/r/a.xml</resultFilePath></task>");

        try
        {
            _ = Assert.Throws<InvalidDataException>(() => TaskFileParser.Parse(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ParseRejectsRelativeResultFilePath()
    {
        string path = WriteTask("<task><commandText>PDF</commandText><filePath>C:/m/a.rvt</filePath><resultFilePath>r/a.xml</resultFilePath></task>");

        try
        {
            _ = Assert.Throws<InvalidDataException>(() => TaskFileParser.Parse(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ParseReadsAutoDimensionOptions()
    {
        string path = WriteTask("<taskFile><commandText>autodim</commandText><filePath>C:/m/a.rvt</filePath><resultFilePath>C:/r/a.xml</resultFilePath><options><outputDirectory>C:/r/run</outputDirectory><replaceForeignDimensions>true</replaceForeignDimensions><largestViewOnly>true</largestViewOnly></options></taskFile>");
        try
        {
            TaskFile task = TaskFileParser.Parse(path);
            Assert.Equal("C:/r/run", task.OutputDirectory);
            Assert.True(task.ReplaceForeignDimensions);
            Assert.True(task.LargestViewOnly);
        }
        finally
        {
            File.Delete(path);
        }
    }
    [Theory]
    [InlineData("<options />")]
    [InlineData("<options><outputDirectory>C:relative</outputDirectory></options>")]
    [InlineData("<options><outputDirectory>relative/run</outputDirectory></options>")]
    [InlineData("<options><outputDirectory>C:/r/run</outputDirectory><replaceForeignDimensions>yes</replaceForeignDimensions></options>")]
    [InlineData("<options><outputDirectory>C:/r/run</outputDirectory><largestViewOnly>yes</largestViewOnly></options>")]
    public void ParseRejectsInvalidAutoDimensionOptions(string options)
    {
        string path = WriteTask($"<taskFile><commandText>AUTODIM</commandText><filePath>C:/m/a.rvt</filePath><resultFilePath>C:/r/a.xml</resultFilePath>{options}</taskFile>");
        try
        {
            _ = Assert.ThrowsAny<Exception>(() => TaskFileParser.Parse(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ExportStillIgnoresReservedOptions()
    {
        string path = WriteTask("<taskFile><commandText>PDF</commandText><filePath>C:/m/a.rvt</filePath><resultFilePath>C:/r/a.xml</resultFilePath><options><replaceForeignDimensions>future</replaceForeignDimensions></options></taskFile>");
        try
        {
            Assert.Equal("PDF", TaskFileParser.Parse(path).CommandText);
        }
        finally
        {
            File.Delete(path);
        }
    }
    [Fact]
    public void TryReadResultFilePathReturnsPathWhenOptionsAreBroken()
    {
        string path = WriteTask("<taskFile><commandText>AUTODIM</commandText><filePath>C:/m/a.rvt</filePath><resultFilePath>C:/r/a.xml</resultFilePath><options><outputDirectory>C:/r/run</outputDirectory><replaceForeignDimensions>True</replaceForeignDimensions></options></taskFile>");
        try
        {
            _ = Assert.ThrowsAny<Exception>(() => TaskFileParser.Parse(path));
            Assert.Equal("C:/r/a.xml", TaskFileParser.TryReadResultFilePath(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TryReadResultFilePathReturnsNullWhenFileIsMalformedOrMissing()
    {
        string path = WriteTask("<taskFile><resultFilePath>C:/r/a.xml</taskFile>");
        try
        {
            Assert.Null(TaskFileParser.TryReadResultFilePath(path));
            Assert.Null(TaskFileParser.TryReadResultFilePath(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml")));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("<resultFilePath>r/a.xml</resultFilePath>")]
    [InlineData("<resultFilePath>   </resultFilePath>")]
    [InlineData("")]
    public void TryReadResultFilePathReturnsNullForUnusablePath(string element)
    {
        string path = WriteTask($"<taskFile><commandText>PDF</commandText>{element}</taskFile>");
        try
        {
            Assert.Null(TaskFileParser.TryReadResultFilePath(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteTask(string xml)
    {
        string path = Path.GetTempFileName();
        File.WriteAllText(path, xml);
        return path;
    }
}
