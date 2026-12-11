using System.Text;
using System.Text.Json.Nodes;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class ShortcutPolicyTests
{
    [Theory]
    [InlineData(@"C:\Program Files\App\app.exe")]
    [InlineData(@"D:\Docs\report.pdf")]
    [InlineData(@"C:\Tools\setup.lnk")]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/a?b=1")]
    [InlineData(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    public void Allows(string target) => Assert.True(ShortcutPolicy.Allowed(target));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"\\server\share\app.exe")]       // network (UNC) program
    [InlineData("app.exe")]                        // not fully qualified
    [InlineData(@"..\app.exe")]
    [InlineData("ftp://example.com/a")]
    [InlineData("file:///C:/app.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData(@"shell:AppsFolder\")]             // prefix with nothing after it
    [InlineData(@"C:\x\run.bat")]
    [InlineData(@"C:\x\run.CMD")]
    [InlineData(@"C:\x\run.ps1")]
    [InlineData(@"C:\x\run.vbs")]
    [InlineData(@"C:\x\run.js")]
    [InlineData(@"C:\x\run.hta")]
    [InlineData(@"C:\x\run.msi")]
    [InlineData(@"C:\x\run.reg")]
    [InlineData(@"C:\x\run.scr")]
    [InlineData(@"C:\x\run.cpl")]
    [InlineData(@"C:\x\run.jar")]
    public void Rejects(string? target) => Assert.False(ShortcutPolicy.Allowed(target));

    // Real gaps found while writing these tests. They are skipped (not fixed) until the owner decides: Windows ignores a trailing dot or
    // space and a ::$DATA stream suffix when it runs a file, and "//server/share" is a UNC path that Path.IsPathFullyQualified accepts.
    [Theory(Skip = "Known gap: Allowed() returns true; decide on a fix (see phase 1 report).")]
    [InlineData(@"C:\x\run.bat.")]
    [InlineData(@"C:\x\run.bat ")]
    [InlineData(@"C:\x\run.bat::$DATA")]
    [InlineData("//server/share/app.exe")]
    public void KnownGapsShouldBeRejected(string target) => Assert.False(ShortcutPolicy.Allowed(target));

    [Fact]
    public void CleanRemovesBadShortcutsAndEmptiesArguments()
    {
        var input = """
        {
          "Shortcuts": [
            { "Name": "Good", "Target": "C:\\Tools\\app.exe", "Arguments": "--evil" },
            { "Name": "Script", "Target": "C:\\Tools\\run.bat", "Arguments": "" },
            { "Name": "Share", "Target": "\\\\server\\share\\a.exe" }
          ],
          "Nested": { "Pins": [ { "target": "C:\\Tools\\x.exe", "arguments": "-y" }, { "Target": "C:\\Tools\\y.ps1" } ] },
          "Other": "kept"
        }
        """;
        var result = JsonNode.Parse(Encoding.UTF8.GetString(ShortcutPolicy.Clean(Encoding.UTF8.GetBytes(input))))!;

        var shortcuts = result["Shortcuts"]!.AsArray();
        Assert.Single(shortcuts);
        Assert.Equal("Good", (string?)shortcuts[0]!["Name"]);
        Assert.Null(shortcuts[0]!["Arguments"]);

        var pins = result["Nested"]!["Pins"]!.AsArray();
        Assert.Single(pins);
        Assert.Null(pins[0]!["arguments"]);
        Assert.Equal("kept", (string?)result["Other"]);
    }

    [Fact]
    public void CleanKeepsJsonNullAsIs() => Assert.Equal("null"u8.ToArray(), ShortcutPolicy.Clean("null"u8.ToArray()));
}
