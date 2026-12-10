using System.Linq;
using TriggerPoint.UI;
using TriggerPoint.UI.Views;
using Xunit;

namespace TriggerPoint.Tests;

public class FileAssociationAndImportArgsTests
{
    [Theory]
    [InlineData(new[] { "--import-package", @"C:\My Packs\help pack.tppack" }, true, @"C:\My Packs\help pack.tppack")]
    [InlineData(new[] { @"C:\My Packs\help pack.TPPACK" }, true, @"C:\My Packs\help pack.TPPACK")]
    [InlineData(new[] { "--minimized", @"D:\Shares\team-pack.tppack" }, true, @"D:\Shares\team-pack.tppack")]
    [InlineData(new[] { "--add-action", @"C:\My Packs\should-not-import.tppack" }, false, "")]
    [InlineData(new[] { "--data-dir", @"C:\folder.tppack", "--minimized" }, false, "")]
    [InlineData(new[] { "--minimized", @"C:\Temp\notes.txt" }, false, "")]
    [InlineData(new[] { "--settings" }, false, "")]
    public void TryExtractImportPackagePath_FromArgs_ParsesCorrectly(string[] args, bool expectedMatch, string expectedPath)
    {
        bool matched = App.TryExtractImportPackagePath(args, out string actualPath);

        Assert.Equal(expectedMatch, matched);
        Assert.Equal(expectedPath, actualPath);
    }

    [Theory]
    [InlineData("--import-package \"C:\\My Packs\\help pack.tppack\"", true, @"C:\My Packs\help pack.tppack")]
    [InlineData("--import-package C:\\Packs\\pack.tppack", true, @"C:\Packs\pack.tppack")]
    [InlineData("\"C:\\My Packs\\help pack.tppack\"", true, @"C:\My Packs\help pack.tppack")]
    [InlineData("--add-action \"C:\\My Packs\\help.tppack\"", false, "")]
    [InlineData("--minimized", false, "")]
    [InlineData("", false, "")]
    public void TryExtractImportPackagePath_FromIpcMessage_ParsesCorrectly(string rawMessage, bool expectedMatch, string expectedPath)
    {
        bool matched = App.TryExtractImportPackagePath(rawMessage, out string actualPath);

        Assert.Equal(expectedMatch, matched);
        Assert.Equal(expectedPath, actualPath);
    }

    [Theory]
    [InlineData(new[] { "--import-package", @"C:\My Packs\help pack.tppack" }, "--import-package \"C:\\My Packs\\help pack.tppack\"")]
    [InlineData(new[] { @"C:\My Packs\help pack.tppack" }, "--import-package \"C:\\My Packs\\help pack.tppack\"")]
    [InlineData(new[] { "--add-action", @"C:\Program Files\My App\app.exe" }, "--add-action \"C:\\Program Files\\My App\\app.exe\"")]
    [InlineData(new[] { "--settings", "--minimized" }, "--settings --minimized")]
    public void BuildIpcPayload_FormatsArgumentsSafely(string[] args, string expectedPayload)
    {
        Assert.Equal(expectedPayload, App.BuildIpcPayload(args));
    }

    [Fact]
    public void SettingsSearchIndex_TppackQuery_FindsFileAssociationSetting()
    {
        var results = SettingsSearchIndex.Search("tppack");

        Assert.Contains(results, r => r.Entry.TargetElementName == "EnableTppackAssociationCheck");
        Assert.Equal("EnableTppackAssociationCheck", results.First().Entry.TargetElementName);
    }
}
