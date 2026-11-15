using CenterStage.WPF.Models;

namespace CenterStage.WPF.Tests;

public sealed class CsvRowTests
{
    [Fact]
    public void NamesAndLocalizedValues_StayInTheirOwnCells()
    {
        Assert.Equal("\"App, \"\"Name\"\"\",\"1,5ms\"", CsvRow.Format("App, \"Name\"", "1,5ms"));
        Assert.Equal("\"Line 1\nLine 2\",\"5\"", CsvRow.Format("Line 1\nLine 2", "5"));
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("\t@SUM(A1)")]
    [InlineData(" +1+1")]
    [InlineData("-1+1")]
    [InlineData("＝1+1")]
    [InlineData("＋1+1")]
    [InlineData("－1+1")]
    [InlineData("＠SUM(A1)")]
    [InlineData("\tname")]
    public void SpreadsheetFormulaPrefixes_AreExportedAsText(string name)
    {
        Assert.Equal("\"\t" + name + "\"", CsvRow.Format(name));
    }
}
