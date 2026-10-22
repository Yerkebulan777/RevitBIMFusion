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

    private static string WriteTask(string xml)
    {
        string path = Path.GetTempFileName();
        File.WriteAllText(path, xml);
        return path;
    }
}
